using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Offside.App.Player;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.App.Win32;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Text;
using Offside.Core.Xtream;

namespace Offside.App.Screens.Live;

/// <summary>Uma barra fina com o canal anterior ou o seguinte e o que está a dar nele.</summary>
public sealed record NeighborBar(string Label, string Name, string? Program);

/// <summary>
/// O player do direto (PlayerScreen.kt): o zapping, o oráculo do canal, as estatísticas, o painel
/// do canal e o erro. A reprodução é do <see cref="LivePlayback"/>.
/// </summary>
public sealed class LivePlayerScreen : Screen
{
    private const long ZapDebounceMs = 400;
    private const long BannerMs = 3_000;
    /// <summary>Quanto as estatísticas ficam depois da primeira imagem, para se ler o formato e a resolução finais.</summary>
    private const long StatsAfterFirstFrameMs = 4_000;
    private const long CursorHideMs = 3_000;
    private const long ClockStepMs = 30_000;

    private readonly AppModel _app;
    private readonly AccountSession _session;
    private readonly ZapContext _context;
    private readonly PlayerSettings _settings;
    private readonly Screen? _returnTo;
    private readonly PlayerInput _input;
    private readonly Later _zap = new();
    private readonly Later _banner = new();
    private readonly Later _statsAfterFirstFrame = new();
    private readonly Later _cursor = new();
    private readonly SemaphoreSlim _zapLock = new(1, 1);
    private readonly DispatcherTimer _clock;

    private ChannelRow _channel;
    private ChannelRow? _previous;
    private ChannelRow? _next;
    private int _neighborsVersion;
    private bool _started;
    private bool _closed;
    private bool _minimized;
    private string? _missingPlayer;
    private bool _bannerVisible = true;
    private bool _panelOpen;
    private bool _statsAfterFrame;
    private long? _firstFrameMs;
    private bool _cursorHidden;
    private long _lastMouseAt;

    private bool _hasProgram;
    private string _programTitle = "";
    private string? _programMeta;
    private double _programProgress;
    private bool _isSport;
    private string? _nextLine;
    private string _clockText = "";

    public LivePlayerScreen(AppModel app, ChannelRow channel, ZapContext context, IReadOnlyList<string> allowedFormats)
    {
        _app = app;
        _session = app.Session;
        _context = context;
        _settings = app.Settings;
        _channel = channel;
        // Quem abriu o player, para lhe devolver o foco no canal ao sair.
        _returnTo = app.Navigator.Current;
        _input = new PlayerInput(app);
        Playback = new LivePlayback(app.Mpv, app.Services.Live, app.Client, _session.Credentials, allowedFormats, _settings);
        Playback.PropertyChanged += OnPlaybackChanged;
        _session.PropertyChanged += OnSessionChanged;
        _clock = new DispatcherTimer(DispatcherPriority.Background);
        _clock.Tick += (_, _) =>
        {
            ScheduleClock();
            UpdateGuide();
        };
        ToggleFavoriteCommand = new Command(ToggleFavorite);
        SelectAudioCommand = new Command(o =>
        {
            if (o is AudioOption option) Playback.SelectAudio(option);
        });
        RetryCommand = new Command(Retry);
        UpdateGuide();
    }

    public override bool ShowsVideo => true;

    public LivePlayback Playback { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand SelectAudioCommand { get; }
    public ICommand RetryCommand { get; }

    public ChannelRow Channel
    {
        get => _channel;
        private set
        {
            var old = _channel;
            if (!Set(ref _channel, value)) return;
            Raise(nameof(ChannelTag));
            Raise(nameof(FavoriteLabel));
            UpdateGuide();
            if (old.StreamId != value.StreamId) LoadNeighbors();
        }
    }

    /// <summary>"PT: Arena 1 FHD" fica "ARENA 1", como a sigla de uma equipa no marcador.</summary>
    public string ChannelTag => BroadcastText.ChannelTag(Channel.Name);

    public string FavoriteLabel => Strings.Get(Channel.Favorite ? "favorite_remove" : "favorite_mark");

    // ---- O oráculo ----

    public bool HasProgram => _hasProgram;
    public string ProgramTitle => _programTitle;
    public string? ProgramMeta => _programMeta;
    public double ProgramProgress => _programProgress;
    public bool IsSport => _isSport;
    public string? NextLine => _nextLine;
    public string ClockText => _clockText;

    /// <summary>"A abrir" ou "A voltar a ligar", numa etiqueta ao lado do programa.</summary>
    public string? Message => _missingPlayer != null
        ? null
        : Playback.State switch
        {
            PlaybackState.Opening => Strings.Get("opening"),
            PlaybackState.Reconnecting => Strings.Get("reconnecting"),
            _ => null,
        };

    /// <summary>A linha por baixo do título: competição, hora e progresso, e a etiqueta de estado.</summary>
    public bool ShowMetaRow => HasProgram || Message != null;

    public bool BannerVisible
    {
        get => _bannerVisible;
        private set
        {
            if (Set(ref _bannerVisible, value)) RaiseOverlay();
        }
    }

    public bool PanelOpen
    {
        get => _panelOpen;
        private set
        {
            if (!Set(ref _panelOpen, value)) return;
            RaiseOverlay();
            UpdateCursor();
        }
    }

    /// <summary>Com o painel aberto, o painel fica por cima do oráculo.</summary>
    public bool ShowLowerThird => BannerVisible || Message != null || PanelOpen;

    public bool ShowPanel => PanelOpen && !Failed;

    public bool ShowHint => BannerVisible || PanelOpen;

    private bool Zapping => BannerVisible && !PanelOpen;

    /// <summary>O canal anterior, anunciado durante o zapping.</summary>
    public NeighborBar? PreviousBar => Zapping ? Bar("channel_previous", _previous) : null;

    public NeighborBar? NextBar => Zapping ? Bar("channel_next", _next) : null;

    public IReadOnlyList<AudioOption> AudioOptions => Playback.AudioOptions;

    public bool ShowAudio => Playback.AudioOptions.Count > 1;

    public bool Failed => _missingPlayer != null || Playback.State == PlaybackState.Failed;

    public string? FailureText => _missingPlayer ?? Playback.Failure;

    public bool ShowStats => _settings.Stats switch
    {
        StatsMode.Off => false,
        StatsMode.OnZap => BannerVisible || PanelOpen || _statsAfterFrame,
        _ => true,
    };

    public string StatsText => FormatStats(Playback.Stats);

    /// <summary>O cursor do rato esconde-se 3 segundos depois de parar, enquanto o canal dá.</summary>
    public bool CursorHidden
    {
        get => _cursorHidden;
        private set => Set(ref _cursorHidden, value);
    }

    // ---- Ciclo de vida ----

    public override void OnShown()
    {
        if (_started || _closed) return;
        _started = true;
        _input.SeedHeldKeys();
        SleepBlocker.Set(true);
        Play();
        ShowBanner();
        ScheduleClock();
        _clock.Start();
        LoadNeighbors();
        UpdateCursor();
    }

    public override void OnClosed()
    {
        if (_closed) return;
        _closed = true;
        _zap.Cancel();
        _banner.Cancel();
        _statsAfterFirstFrame.Cancel();
        _cursor.Cancel();
        _clock.Stop();
        _session.PropertyChanged -= OnSessionChanged;
        Playback.PropertyChanged -= OnPlaybackChanged;
        Playback.Dispose();
        _input.Flush();
        SleepBlocker.Set(false);
        DisplayModes.Restore();
    }

    /// <summary>Minimizar fecha logo a ligação, para não gastar o limite da conta (o ON_STOP da TV).</summary>
    public override void OnMinimized()
    {
        if (_closed) return;
        _minimized = true;
        _zap.Cancel();
        Playback.Stop();
        SleepBlocker.Set(false);
    }

    public override void OnRestored()
    {
        if (_closed || !_minimized) return;
        _minimized = false;
        SleepBlocker.Set(true);
        Play();
        ShowBanner();
    }

    // ---- Teclado e rato ----

    public override bool OnKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var repeat = _input.KeyDown(key, e.IsRepeat) > 0;
        if (_input.Shortcut(key, repeat)) return true;
        // Com o painel aberto, as setas e o Enter são dos botões dele.
        if (ShowPanel) return false;
        switch (key)
        {
            // Também funciona num canal com erro, para nunca ficar preso nele.
            case Key.Up or Key.PageUp or Key.MediaPreviousTrack:
                Zap(forward: false);
                return true;
            case Key.Down or Key.PageDown or Key.MediaNextTrack:
                Zap(forward: true);
                return true;
            // I volta a mostrar o oráculo e, com elas ligadas, as estatísticas.
            case Key.I when (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0:
                if (!repeat) ShowBanner();
                return true;
            case Key.Enter:
                // Com erro, o Enter é do botão "Tentar de novo".
                if (Failed) return false;
                // A repetição do Enter que abriu o canal não abre o painel.
                if (!repeat) PanelOpen = true;
                return true;
            default:
                return false;
        }
    }

    public void OnKeyUp(Key key) => _input.KeyUp(key);

    /// <summary>A vista já ouve as teclas largadas: acerta as que estão em baixo.</summary>
    public void OnViewLoaded() => _input.SeedHeldKeys();

    public void OnDeactivated() => _input.ReleaseAll();

    /// <summary>A roda muda o volume. O zapping é com as setas, como no comando da TV.</summary>
    public override bool OnWheel(int delta)
    {
        _input.Wheel(delta);
        return true;
    }

    /// <summary>Esc fecha o painel; sem painel, sai do player.</summary>
    public override bool OnBack()
    {
        if (ShowPanel)
        {
            PanelOpen = false;
            return true;
        }
        Exit();
        return true;
    }

    /// <summary>Um clique no vídeo abre ou fecha o painel do canal.</summary>
    public void OnClick()
    {
        if (ShowPanel) PanelOpen = false;
        else if (!Failed) PanelOpen = true;
    }

    public void OnMouseMoved()
    {
        var now = Environment.TickCount64;
        // O rato manda dezenas de eventos por segundo: os temporizadores só se refazem de vez em quando.
        if (!CursorHidden && now - _lastMouseAt < 250) return;
        _lastMouseAt = now;
        CursorHidden = false;
        ShowBanner();
        UpdateCursor();
    }

    // ---- Ações ----

    private void Play()
    {
        try
        {
            Playback.Play(Channel.StreamId);
            SetMissingPlayer(null);
        }
        catch (Exception e) when (e is DllNotFoundException or InvalidOperationException)
        {
            SetMissingPlayer(Strings.Get("mpv_missing"));
        }
    }

    private void Retry()
    {
        if (_missingPlayer != null) Play();
        else Playback.Retry();
    }

    private void SetMissingPlayer(string? message)
    {
        if (_missingPlayer == message) return;
        _missingPlayer = message;
        RaiseOverlay();
        UpdateCursor();
    }

    private async void Zap(bool forward)
    {
        ShowBanner();
        // Um toque de cada vez: com a tecla premida, cada canal parte do anterior.
        await _zapLock.WaitAsync();
        try
        {
            if (_closed) return;
            var neighbor = await _session.Library.NeighborAsync(_context, Channel, forward);
            if (neighbor != null && !_closed) Channel = neighbor;
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or OperationCanceledException)
        {
            return;
        }
        finally
        {
            _zapLock.Release();
        }
        if (_closed || _minimized) return;
        // O nome muda logo, mas o stream só abre quando as teclas param.
        _zap.Run(ZapDebounceMs, () =>
        {
            if (!_closed && !_minimized) Play();
        });
    }

    private void ShowBanner()
    {
        BannerVisible = true;
        _banner.Run(BannerMs, () => BannerVisible = false);
    }

    private void ToggleFavorite()
    {
        var favorite = !Channel.Favorite;
        _session.SetFavorite(Channel.StreamId, favorite);
        Channel = Channel with { Favorite = favorite };
    }

    /// <summary>Volta à lista com o foco no canal que estava a ver.</summary>
    private void Exit()
    {
        if (_closed) return;
        _zap.Cancel();
        var channel = Channel;
        if (_returnTo is IChannelFocus target) target.FocusChannel = channel;
        _app.Navigator.Pop();
        if (_app.Navigator.Current is IChannelFocus current && !ReferenceEquals(current, _returnTo)) current.FocusChannel = channel;
    }

    private void UpdateCursor()
    {
        _cursor.Cancel();
        if (PanelOpen || Failed)
        {
            CursorHidden = false;
            return;
        }
        _cursor.Run(CursorHideMs, () =>
        {
            if (!PanelOpen && !Failed && !_closed) CursorHidden = true;
        });
    }

    // ---- Estado da reprodução ----

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed) return;
        switch (e.PropertyName)
        {
            case nameof(LivePlayback.State):
            case nameof(LivePlayback.Failure):
                RaiseOverlay();
                UpdateCursor();
                break;
            case nameof(LivePlayback.Stats):
                OnFirstFrame(Playback.Stats.FirstFrameMs);
                Raise(nameof(StatsText));
                break;
            case nameof(LivePlayback.AudioOptions):
                Raise(nameof(AudioOptions));
                Raise(nameof(ShowAudio));
                break;
            case nameof(LivePlayback.DetectedFrameRate):
                ApplyFrameRate(Playback.DetectedFrameRate);
                break;
        }
    }

    /// <summary>
    /// No modo "ao mudar de canal", as estatísticas acompanham o oráculo e ficam mais um pouco
    /// depois da primeira imagem, quando a resolução e o codec já são os finais.
    /// </summary>
    private void OnFirstFrame(long? firstFrameMs)
    {
        if (firstFrameMs == _firstFrameMs) return;
        _firstFrameMs = firstFrameMs;
        // Como o LaunchedEffect da TV: um canal novo cancela a espera, sem esconder já.
        _statsAfterFirstFrame.Cancel();
        if (firstFrameMs == null) return;
        _statsAfterFrame = true;
        Raise(nameof(ShowStats));
        _statsAfterFirstFrame.Run(StatsAfterFirstFrameMs, () =>
        {
            _statsAfterFrame = false;
            Raise(nameof(ShowStats));
        });
    }

    /// <summary>Muda a frequência do monitor para a do canal. "Só se for sem cortes" não muda no PC.</summary>
    private void ApplyFrameRate(float? frameRate)
    {
        if (frameRate is not { } fps || _minimized || _settings.FrameRate != FrameRateMode.Always) return;
        if (Application.Current?.MainWindow is { } window) DisplayModes.Apply(window, fps);
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountSession.Guide) && !_closed) UpdateGuide();
    }

    private void RaiseOverlay()
    {
        Raise(nameof(Message));
        Raise(nameof(ShowMetaRow));
        Raise(nameof(Failed));
        Raise(nameof(FailureText));
        Raise(nameof(ShowLowerThird));
        Raise(nameof(ShowPanel));
        Raise(nameof(ShowHint));
        Raise(nameof(PreviousBar));
        Raise(nameof(NextBar));
        Raise(nameof(ShowStats));
    }

    // ---- Guia ----

    private void ScheduleClock()
    {
        var now = PlayerInput.NowMs;
        // Avança no início de cada meio minuto, como o rememberNow da TV.
        _clock.Interval = TimeSpan.FromMilliseconds(ClockStepMs - now % ClockStepMs + 50);
    }

    /// <summary>O programa atual com a hora e o progresso e, por baixo, o seguinte. Sem guia, fica só o canal.</summary>
    private void UpdateGuide()
    {
        var now = PlayerInput.NowMs;
        var guide = _session.Guide;
        var upcoming = guide.Upcoming(Channel.StreamId, now, 2);
        var current = upcoming.Count > 0 && upcoming[0].StartMs <= now ? upcoming[0] : null;
        var next = upcoming.FirstOrDefault(p => p.StartMs > now);
        _hasProgram = current != null;
        if (current != null)
        {
            var match = ProgramTitles.ProgramTitle(current.Title, current.Sport);
            _programTitle = current.Sport ? match.Title.ToUpper(Strings.Culture) : current.Title;
            var range = $"{PlayerInput.Time(current.StartMs)}–{PlayerInput.Time(current.StopMs)}";
            _programMeta = match.Competition != null ? $"{match.Competition} · {range}" : range;
            _programProgress = current.Progress(now);
            _isSport = current.Sport;
        }
        else
        {
            _programTitle = Channel.Name;
            _programMeta = null;
            _programProgress = 0;
            _isSport = false;
        }
        _nextLine = next != null ? $"{PlayerInput.Time(next.StartMs)}  {next.Title}" : null;
        _clockText = PlayerInput.Time(now);
        Raise(nameof(HasProgram));
        Raise(nameof(ShowMetaRow));
        Raise(nameof(ProgramTitle));
        Raise(nameof(ProgramMeta));
        Raise(nameof(ProgramProgress));
        Raise(nameof(IsSport));
        Raise(nameof(NextLine));
        Raise(nameof(ClockText));
        Raise(nameof(PreviousBar));
        Raise(nameof(NextBar));
    }

    /// <summary>O canal anterior e o seguinte, anunciados durante o zapping.</summary>
    private async void LoadNeighbors()
    {
        var channel = Channel;
        var version = ++_neighborsVersion;
        try
        {
            var previous = await _session.Library.NeighborAsync(_context, channel, forward: false);
            var next = await _session.Library.NeighborAsync(_context, channel, forward: true);
            if (version != _neighborsVersion || _closed) return;
            _previous = previous?.StreamId == channel.StreamId ? null : previous;
            _next = next?.StreamId == channel.StreamId ? null : next;
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or OperationCanceledException)
        {
            return;
        }
        Raise(nameof(PreviousBar));
        Raise(nameof(NextBar));
    }

    private NeighborBar? Bar(string label, ChannelRow? channel)
    {
        if (channel == null) return null;
        var program = _session.Guide.Now(channel.StreamId, PlayerInput.NowMs);
        return new NeighborBar(Strings.Get(label).ToUpper(Strings.Culture), channel.Name, program?.Title);
    }

    private static string FormatStats(PlaybackStats stats)
    {
        var culture = Strings.Culture;
        var text = new StringBuilder();
        text.AppendLine(stats.Format switch
        {
            StreamFormat.MpegTs => "MPEG-TS",
            StreamFormat.Hls => "HLS",
            _ => "—",
        });
        var width = stats.Width?.ToString(CultureInfo.InvariantCulture) ?? "?";
        var height = stats.Height?.ToString(CultureInfo.InvariantCulture) ?? "?";
        var fps = stats.Fps?.ToString("0.0", culture) ?? "?";
        text.AppendLine($"{width}x{height}, {fps} fps");
        text.AppendLine(stats.Codec ?? "—");
        text.AppendLine(Strings.Get("stats_startup", stats.FirstFrameMs is { } ms ? $"{ms} ms" : "—"));
        text.AppendLine($"Buffer: {(stats.BufferedMs / 1000f).ToString("0.0", culture)} s");
        text.AppendLine(Strings.Get("stats_stalls", stats.Rebuffers, stats.Reconnects));
        text.Append(Strings.Get("stats_dropped", stats.DroppedFrames));
        return text.ToString();
    }
}
