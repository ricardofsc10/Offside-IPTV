using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Offside.App.Player;
using Offside.App.Screens.Live;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.App.Win32;
using Offside.Core.Library;
using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Text;

namespace Offside.App.Screens.Vod;

/// <summary>Os separadores do painel que abre com Baixo ou com o botão direito. Mudam com Esquerda e Direita.</summary>
public enum VodPanelTab { Picture, Audio, Subtitles }

/// <summary>Um separador do painel, que também se escolhe com o rato.</summary>
public sealed record VodPanelTabItem(string Label, bool Selected, ICommand Command);

/// <summary>Uma linha do painel. <paramref name="FirstOther"/> marca a primeira das outras línguas.</summary>
public sealed record VodPanelChoice(string Label, bool Selected, bool FirstOther, ICommand Command);

/// <summary>
/// O player dos filmes e episódios (VodPlayerScreen.kt): os controlos, os saltos com as setas e
/// com o rato, o painel da imagem, do áudio e das legendas, o episódio seguinte e o erro.
/// </summary>
public sealed class VodPlayerScreen : Screen
{
    private const long ControlsMs = 4_000;
    private const long SeekApplyMs = 600;
    private const int NextEpisodeSeconds = 10;
    private const long ExitConfirmMs = 3_000;
    private const long CursorHideMs = 3_000;

    private readonly AppModel _app;
    private readonly AccountSession _session;
    private readonly Screen? _returnTo;
    private readonly PlayerInput _input;
    private readonly Later _controls = new();
    private readonly Later _seek = new();
    private readonly Later _exitArm = new();
    private readonly Later _cursor = new();

    private VodPlayRequest _request;
    private bool _started;
    private bool _closed;
    private bool _minimized;
    private string? _missingPlayer;
    private bool _controlsVisible = true;
    private long? _pendingSeekMs;
    private bool _exitArmed;
    private bool _panelOpen;
    // Abre sempre no último separador usado. O primeiro é o das legendas.
    private VodPanelTab _panelTab = VodPanelTab.Subtitles;
    private bool _showOthers;
    private bool _othersOpenedNow;
    private IReadOnlyList<VodPanelTabItem> _tabs = [];
    private IReadOnlyList<VodPanelChoice> _choices = [];
    private int _focusIndex;
    private VodPlayRequest? _next;
    private int? _countdown;
    // Muda ao sair do fim do ficheiro: a contagem para o episódio seguinte que estiver a correr para.
    private int _endVersion;
    private bool _cursorHidden;
    private long _lastMouseAt;

    public VodPlayerScreen(AppModel app, VodPlayRequest request)
    {
        _app = app;
        _session = app.Session;
        _request = request;
        _returnTo = app.Navigator.Current;
        _input = new PlayerInput(app);
        // A posição grava-se no ficheiro que está a dar, que muda quando o episódio seguinte começa.
        Playback = new VodPlayback(app.Mpv, app.Services.Api, (position, duration) =>
            _session.SaveProgress(_request.Kind, _request.Id, _request.SeriesId, position, duration));
        Playback.PropertyChanged += OnPlaybackChanged;
        RetryCommand = new Command(Retry);
        PlayNowCommand = new Command(() =>
        {
            if (_next is { } next) OpenNext(next);
        });
        CancelNextCommand = new Command(Exit);
    }

    public override bool ShowsVideo => true;

    public VodPlayback Playback { get; }
    public ICommand RetryCommand { get; }
    public ICommand PlayNowCommand { get; }
    public ICommand CancelNextCommand { get; }

    public VodPlayRequest Request
    {
        get => _request;
        private set
        {
            if (!Set(ref _request, value)) return;
            Raise(nameof(Title));
            Raise(nameof(Subtitle));
        }
    }

    public string Title => Request.Title;

    public string? Subtitle => Request.Subtitle?.ToUpper(Strings.Culture);

    // ---- Controlos ----

    public bool ControlsVisible
    {
        get => _controlsVisible;
        private set
        {
            if (Set(ref _controlsVisible, value)) Raise(nameof(ShowControls));
        }
    }

    public bool ShowControls => ControlsVisible || Message != null || _pendingSeekMs != null;

    /// <summary>"A abrir", "A voltar a ligar" ou "A carregar".</summary>
    public string? Message => _missingPlayer != null
        ? null
        : Playback.State switch
        {
            VodState.Opening => Strings.Get("opening"),
            VodState.Reconnecting => Strings.Get("reconnecting"),
            VodState.Buffering => Strings.Get("loading"),
            _ => null,
        };

    private long ShownPositionMs => _pendingSeekMs ?? Playback.PositionMs;

    /// <summary>A parte vista, de 0 a 1. A barra não se espelha em árabe: a seta para a direita avança.</summary>
    public double Fraction =>
        Playback.DurationMs is { } duration && duration > 0 ? Math.Clamp((double)ShownPositionMs / duration, 0, 1) : 0;

    public string TimeText
    {
        get
        {
            var parts = new List<string>();
            if (Playback.State == VodState.Paused) parts.Add(Strings.Get("paused"));
            if (Message is { } message) parts.Add(message);
            var duration = Playback.DurationMs is { } d ? Offside.Core.Text.VodFormat.FormatClock(d) : "--:--";
            parts.Add($"{Offside.Core.Text.VodFormat.FormatClock(ShownPositionMs)} / {duration}");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>O primeiro Esc só avisa. Sair a meio do filme pede um segundo Esc dentro de 3 segundos.</summary>
    public string? Notice => _exitArmed ? Strings.Get("press_back_again") : null;

    public bool Failed => _missingPlayer != null || Playback.State == VodState.Failed;

    public string? FailureText => _missingPlayer ?? Playback.Failure;

    // ---- Episódio seguinte ----

    public int? Countdown
    {
        get => _countdown;
        private set
        {
            if (!Set(ref _countdown, value)) return;
            Raise(nameof(ShowNext));
            Raise(nameof(CountdownText));
            Raise(nameof(ShowPanel));
            UpdateCursor();
        }
    }

    public bool ShowNext => !Failed && _countdown != null && _next != null;

    public string? CountdownText => _countdown is { } seconds ? Strings.Get("next_in", seconds) : null;

    public string? NextTitle => _next is { } next ? next.Subtitle ?? next.Title : null;

    // ---- Painel ----

    public bool PanelOpen
    {
        get => _panelOpen;
        private set
        {
            if (!Set(ref _panelOpen, value)) return;
            if (value)
            {
                // As outras línguas só aparecem a pedido, ou se uma delas estiver ligada.
                _showOthers = Playback.OtherTextOptions.Any(o => o.Selected);
                _othersOpenedNow = false;
                RebuildPanel();
            }
            Raise(nameof(ShowPanel));
            UpdateControlsTimer();
            UpdateCursor();
        }
    }

    public bool ShowPanel => PanelOpen && !Failed && !ShowNext;

    public VodPanelTab PanelTab
    {
        get => _panelTab;
        private set
        {
            if (Set(ref _panelTab, value)) RebuildPanel();
        }
    }

    public IReadOnlyList<VodPanelTabItem> Tabs
    {
        get => _tabs;
        private set => Set(ref _tabs, value);
    }

    public IReadOnlyList<VodPanelChoice> Choices
    {
        get => _choices;
        private set
        {
            _choices = value;
            Raise(nameof(ShowEmpty));
            Raise();
        }
    }

    /// <summary>A linha que recebe o foco: a escolhida, ou a primeira das outras línguas quando se abrem.</summary>
    public int FocusIndex => _focusIndex;

    public bool ShowEmpty => _choices.Count == 0;

    public string EmptyText => PanelTab switch
    {
        VodPanelTab.Audio => Strings.Get("no_audio"),
        VodPanelTab.Subtitles => Strings.Get("no_subtitles"),
        _ => "",
    };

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
        Open(Request);
        UpdateControlsTimer();
        UpdateCursor();
    }

    public override void OnClosed()
    {
        if (_closed) return;
        _closed = true;
        _endVersion++;
        _controls.Cancel();
        _seek.Cancel();
        _exitArm.Cancel();
        _cursor.Cancel();
        Playback.PropertyChanged -= OnPlaybackChanged;
        // Guarda a posição e larga o mpv para o direto o poder usar.
        Playback.Dispose();
        _input.Flush();
        SleepBlocker.Set(false);
        DisplayModes.Restore();
    }

    /// <summary>Minimizar fecha logo a ligação e guarda a posição (o ON_STOP da TV).</summary>
    public override void OnMinimized()
    {
        if (_closed) return;
        _minimized = true;
        ApplySeekNow();
        Playback.Stop();
        SleepBlocker.Set(false);
    }

    public override void OnRestored()
    {
        if (_closed || !_minimized) return;
        _minimized = false;
        SleepBlocker.Set(true);
        if (_missingPlayer != null) Open(Request);
        else Playback.Resume();
    }

    // ---- Teclado e rato ----

    public override bool OnKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var repeats = _input.KeyDown(key, e.IsRepeat);
        var repeat = repeats > 0;
        if (_input.Shortcut(key, repeat)) return true;
        if (ShowPanel && key is Key.Left or Key.Right)
        {
            // Em árabe os separadores ficam da direita para a esquerda, e as setas acompanham-nos.
            var step = (key == Key.Right) != Strings.IsRightToLeft ? 1 : -1;
            PanelTab = (VodPanelTab)Math.Clamp((int)PanelTab + step, 0, (int)VodPanelTab.Subtitles);
            return true;
        }
        // Com o painel, o erro ou a contagem, as teclas são dos botões.
        if (ShowPanel || Failed || ShowNext) return false;
        switch (key)
        {
            case Key.Left or Key.Right:
                SeekBy(key == Key.Right, repeats);
                return true;
            case Key.Enter or Key.Space or Key.MediaPlayPause:
                // A repetição do Enter que abriu o ficheiro não pausa.
                if (!repeat) TogglePause();
                return true;
            case Key.Down:
                if (!repeat)
                {
                    PanelOpen = true;
                    ShowControlsNow();
                }
                return true;
            case Key.Up:
                ShowControlsNow();
                return true;
            default:
                return false;
        }
    }

    public void OnKeyUp(Key key) => _input.KeyUp(key);

    /// <summary>A vista já ouve as teclas largadas: acerta as que estão em baixo.</summary>
    public void OnViewLoaded() => _input.SeedHeldKeys();

    public void OnDeactivated() => _input.ReleaseAll();

    public override bool OnWheel(int delta)
    {
        _input.Wheel(delta);
        return true;
    }

    /// <summary>
    /// Com o painel aberto, Esc fecha só o painel. A meio do filme, sair pede dois toques, para um
    /// Esc a mais não fechar o filme. Com uma falha ou na contagem do episódio seguinte, um toque chega.
    /// </summary>
    public override bool OnBack()
    {
        if (ShowPanel)
        {
            PanelOpen = false;
        }
        else if (Failed || ShowNext || _exitArmed)
        {
            Exit();
        }
        else
        {
            SetExitArmed(true);
            _exitArm.Run(ExitConfirmMs, () => SetExitArmed(false));
            ShowControlsNow();
        }
        return true;
    }

    /// <summary>Um clique no vídeo pausa ou continua. Com o painel aberto, fecha o painel.</summary>
    public void OnClick()
    {
        if (ShowPanel)
        {
            PanelOpen = false;
            return;
        }
        if (Failed || ShowNext) return;
        TogglePause();
    }

    /// <summary>O botão direito abre e fecha o painel, como a seta para baixo.</summary>
    public void OnRightClick()
    {
        if (ShowPanel)
        {
            PanelOpen = false;
            return;
        }
        if (Failed || ShowNext) return;
        PanelOpen = true;
        ShowControlsNow();
    }

    public void OnMouseMoved()
    {
        var now = Environment.TickCount64;
        // O rato manda dezenas de eventos por segundo: os temporizadores só se refazem de vez em quando.
        if (!CursorHidden && now - _lastMouseAt < 250) return;
        _lastMouseAt = now;
        CursorHidden = false;
        ShowControlsNow();
        UpdateCursor();
    }

    /// <summary>Arrastar na barra do tempo mostra a posição; largar salta logo para ela.</summary>
    public void SeekToFraction(double fraction, bool apply)
    {
        if (Failed || Playback.State == VodState.Ended || Playback.DurationMs is not { } duration || duration <= 0) return;
        _pendingSeekMs = (long)(Math.Clamp(fraction, 0, 1) * duration);
        _seek.Cancel();
        ShowControlsNow();
        RaisePosition();
        if (apply) ApplySeekNow();
    }

    // ---- Ações ----

    private void Open(VodPlayRequest request)
    {
        try
        {
            Playback.Open(request.Url, request.StartMs, _app.Settings.VideoFit);
            SetMissingPlayer(null);
        }
        catch (Exception e) when (e is DllNotFoundException or InvalidOperationException)
        {
            SetMissingPlayer(Strings.Get("mpv_missing"));
        }
    }

    private void Retry()
    {
        if (_missingPlayer != null) Open(Request);
        else Playback.Retry();
    }

    private void SetMissingPlayer(string? message)
    {
        if (_missingPlayer == message) return;
        _missingPlayer = message;
        RaiseState();
    }

    private void TogglePause()
    {
        Playback.TogglePause();
        ShowControlsNow();
    }

    private void SeekBy(bool forward, int repeatCount)
    {
        if (Failed || Playback.State == VodState.Ended) return;
        // Com a tecla premida, os saltos aumentam.
        var step = SeekSteps.StepMs(repeatCount);
        var from = _pendingSeekMs ?? Playback.PositionMs;
        _pendingSeekMs = SeekSteps.Target(from, forward ? step : -step, Playback.DurationMs);
        ShowControlsNow();
        RaisePosition();
        // Os saltos somam-se e o mpv só salta quando as teclas param.
        _seek.Run(SeekApplyMs, ApplySeekNow);
    }

    private void ApplySeekNow()
    {
        _seek.Cancel();
        if (_pendingSeekMs is not { } target) return;
        _pendingSeekMs = null;
        Playback.SeekTo(target);
        RaisePosition();
    }

    private void ShowControlsNow()
    {
        ControlsVisible = true;
        UpdateControlsTimer();
    }

    /// <summary>Os controlos desaparecem sozinhos só enquanto o filme anda.</summary>
    private void UpdateControlsTimer()
    {
        if (Playback.State == VodState.Playing && !PanelOpen)
        {
            _controls.Run(ControlsMs, () => ControlsVisible = false);
        }
        else
        {
            _controls.Cancel();
            ControlsVisible = true;
        }
    }

    private void SetExitArmed(bool armed)
    {
        if (_exitArmed == armed) return;
        _exitArmed = armed;
        Raise(nameof(Notice));
    }

    private void UpdateCursor()
    {
        _cursor.Cancel();
        if (!CanHideCursor())
        {
            CursorHidden = false;
            return;
        }
        _cursor.Run(CursorHideMs, () =>
        {
            if (CanHideCursor() && !_closed) CursorHidden = true;
        });
    }

    private bool CanHideCursor() => Playback.State == VodState.Playing && !ShowPanel && !Failed && !ShowNext;

    /// <summary>Sai do player. Na série, o foco volta ao último episódio visto.</summary>
    private void Exit()
    {
        if (_closed) return;
        _endVersion++;
        ApplySeekNow();
        Playback.Stop();
        var last = Request;
        var episode = last.Kind == ProgressKind.Episode ? last.Id : (long?)null;
        if (episode != null && _returnTo is IEpisodeFocus target) target.FocusEpisodeId = episode;
        _app.Navigator.Pop();
        if (episode != null && _app.Navigator.Current is IEpisodeFocus current && !ReferenceEquals(current, _returnTo))
        {
            current.FocusEpisodeId = episode;
        }
    }

    /// <summary>No fim de um episódio, o seguinte começa sozinho ao fim de 10 segundos.</summary>
    private async void OnEnded()
    {
        var version = ++_endVersion;
        var playing = Request;
        VodPlayRequest? upcoming = null;
        if (playing.SeriesId is { } seriesId)
        {
            try
            {
                if (await _session.Vod.NextEpisodeAsync(seriesId, playing.Id) is { } episode)
                {
                    var resume = ProgressPolicy.ResumePositionMs(episode.PositionMs, episode.DurationMs, episode.Finished);
                    upcoming = _app.EpisodeRequest(playing.Title, episode, resume);
                }
            }
            catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or OperationCanceledException)
            {
                upcoming = null;
            }
        }
        if (version != _endVersion || _closed) return;
        if (upcoming == null)
        {
            Exit();
            return;
        }
        _next = upcoming;
        Raise(nameof(NextTitle));
        for (var seconds = NextEpisodeSeconds; seconds >= 1; seconds--)
        {
            Countdown = seconds;
            await Task.Delay(1_000);
            if (version != _endVersion || _closed) return;
        }
        OpenNext(upcoming);
    }

    private void OpenNext(VodPlayRequest target)
    {
        if (_closed) return;
        _endVersion++;
        _next = null;
        Countdown = null;
        Raise(nameof(NextTitle));
        Request = target;
        Open(target);
        // Com a janela minimizada, o episódio fica pronto e só abre a ligação ao voltar.
        if (_minimized) Playback.Stop();
        ShowControlsNow();
    }

    // ---- Estado da reprodução ----

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed) return;
        switch (e.PropertyName)
        {
            case nameof(VodPlayback.State):
                if (Playback.State == VodState.Ended) OnEnded();
                else _endVersion++;
                RaiseState();
                UpdateControlsTimer();
                break;
            case nameof(VodPlayback.Failure):
                RaiseState();
                break;
            case nameof(VodPlayback.PositionMs):
            case nameof(VodPlayback.DurationMs):
                RaisePosition();
                break;
            case nameof(VodPlayback.AudioOptions):
            case nameof(VodPlayback.TextOptions):
            case nameof(VodPlayback.OtherTextOptions):
                if (PanelOpen) RebuildPanel();
                break;
            case nameof(VodPlayback.DetectedFrameRate):
                ApplyFrameRate(Playback.DetectedFrameRate);
                break;
        }
    }

    private void RaiseState()
    {
        Raise(nameof(Message));
        Raise(nameof(ShowControls));
        Raise(nameof(Failed));
        Raise(nameof(FailureText));
        Raise(nameof(ShowNext));
        Raise(nameof(ShowPanel));
        RaisePosition();
        UpdateCursor();
    }

    private void RaisePosition()
    {
        Raise(nameof(Fraction));
        Raise(nameof(TimeText));
        Raise(nameof(ShowControls));
    }

    /// <summary>Muda a frequência do monitor para a do filme. "Só se for sem cortes" não muda no PC.</summary>
    private void ApplyFrameRate(float? frameRate)
    {
        if (frameRate is not { } fps || _minimized || _app.Settings.FrameRate != FrameRateMode.Always) return;
        if (Application.Current?.MainWindow is { } window) DisplayModes.Apply(window, fps);
    }

    // ---- Painel ----

    private void RebuildPanel()
    {
        var tab = PanelTab;
        Tabs = Enum.GetValues<VodPanelTab>()
            .Select(entry => new VodPanelTabItem(TabLabel(entry).ToUpper(Strings.Culture), entry == tab, new Command(() => PanelTab = entry)))
            .ToList();
        var choices = new List<VodPanelChoice>();
        switch (tab)
        {
            case VodPanelTab.Picture:
                var fit = _app.Settings.VideoFit;
                foreach (var entry in Enum.GetValues<VideoFit>())
                {
                    choices.Add(new VodPanelChoice(FitLabel(entry), entry == fit, false, new Command(() => ChooseFit(entry))));
                }
                break;
            case VodPanelTab.Audio:
                foreach (var option in Playback.AudioOptions)
                {
                    choices.Add(new VodPanelChoice(option.Label, option.Selected, false, new Command(() => Playback.SelectAudio(option))));
                }
                break;
            default:
                foreach (var option in Playback.TextOptions)
                {
                    choices.Add(new VodPanelChoice(option.Label, option.Selected, false, new Command(() => Playback.SelectText(option))));
                }
                var others = Playback.OtherTextOptions;
                if (others.Count > 0)
                {
                    if (_showOthers)
                    {
                        for (var i = 0; i < others.Count; i++)
                        {
                            var option = others[i];
                            choices.Add(new VodPanelChoice(option.Label, option.Selected, i == 0, new Command(() => Playback.SelectText(option))));
                        }
                    }
                    else
                    {
                        choices.Add(new VodPanelChoice(Strings.Get("other_languages", others.Count), false, false, new Command(() =>
                        {
                            _showOthers = true;
                            _othersOpenedNow = true;
                            RebuildPanel();
                        })));
                    }
                }
                break;
        }
        // O botão "Outras línguas" desaparece ao abri-las, e o foco passa para a primeira.
        _focusIndex = _othersOpenedNow
            ? Math.Max(0, choices.FindIndex(c => c.FirstOther))
            : Math.Max(0, choices.FindIndex(c => c.Selected));
        _othersOpenedNow = false;
        Raise(nameof(FocusIndex));
        Raise(nameof(EmptyText));
        Choices = choices;
    }

    private void ChooseFit(VideoFit fit)
    {
        _app.UpdateSettings(_app.Settings with { VideoFit = fit });
        Playback.SetFit(fit);
        RebuildPanel();
    }

    private static string TabLabel(VodPanelTab tab) => tab switch
    {
        VodPanelTab.Picture => Strings.Get("panel_picture"),
        VodPanelTab.Audio => Strings.Get("track_audio"),
        _ => Strings.Get("track_subtitles"),
    };

    private static string FitLabel(VideoFit fit) => fit switch
    {
        VideoFit.Fill => Strings.Get("fit_fill"),
        VideoFit.Stretch => Strings.Get("fit_stretch"),
        _ => Strings.Get("fit_fit"),
    };
}
