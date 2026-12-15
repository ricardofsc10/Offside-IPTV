using System.Diagnostics;
using System.Globalization;
using Offside.App.Mpv;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Diagnostics;
using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Text;

namespace Offside.App.Player;

public enum VodState { Opening, Playing, Paused, Buffering, Reconnecting, Ended, Failed }

/// <summary>
/// Reprodução de um filme ou episódio. Ao contrário do direto, usa um buffer grande, permite pausar
/// e saltar, e retoma na posição certa depois de uma falha. O mpv desenha as legendas.
/// Só se usa na thread da interface. Nunca regista URLs, porque contêm as credenciais.
/// </summary>
/// <param name="onSaveProgress">Chamado a cada 10 segundos, ao pausar, ao sair e no fim.</param>
public sealed class VodPlayback(MpvHost host, HttpClient http, Action<long, long> onSaveProgress) : Observable, IDisposable
{
    private const string LogTag = "OffsideStats";
    private const long MonitorIntervalMs = 500;
    private const long SaveIntervalMs = 10_000;

    private readonly Later _retry = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private System.Windows.Threading.DispatcherTimer? _monitor;
    private MpvPlayer? _player;

    private string? _url;
    private int _attempt;
    // Muda a cada ficheiro aberto ou fechado, para uma tentativa atrasada não abrir o ficheiro errado.
    private int _session;
    private long? _entry;
    private bool _loaded;
    private bool _paused;
    private bool _pausedForCache;
    private long _resumeAtMs;
    // Em pausa ao minimizar, continua em pausa ao voltar.
    private bool _resumePaused;
    private VodFailureKind? _lastFailure;
    // As legendas portuguesas são escolhidas uma vez por ficheiro. Depois manda quem vê.
    private bool _subtitlesChosen;
    private bool _subtitlesOff;
    private long _lastSaveAt;
    private VideoFit _fit = VideoFit.Fit;

    private VodState _state = VodState.Opening;
    private string? _failure;
    private long _positionMs;
    private long? _durationMs;
    private IReadOnlyList<TrackOption> _audio = [];
    private IReadOnlyList<TrackOption> _text = [];
    private IReadOnlyList<TrackOption> _otherText = [];
    private float? _frameRate;

    public VodState State
    {
        get => _state;
        private set => Set(ref _state, value);
    }

    public string? Failure
    {
        get => _failure;
        private set => Set(ref _failure, value);
    }

    public long PositionMs
    {
        get => _positionMs;
        private set => Set(ref _positionMs, value);
    }

    public long? DurationMs
    {
        get => _durationMs;
        private set => Set(ref _durationMs, value);
    }

    public IReadOnlyList<TrackOption> AudioOptions
    {
        get => _audio;
        private set => Set(ref _audio, value);
    }

    /// <summary>"Desligadas", inglês e português, por esta ordem.</summary>
    public IReadOnlyList<TrackOption> TextOptions
    {
        get => _text;
        private set => Set(ref _text, value);
    }

    /// <summary>Legendas noutras línguas, escondidas por defeito.</summary>
    public IReadOnlyList<TrackOption> OtherTextOptions
    {
        get => _otherText;
        private set => Set(ref _otherText, value);
    }

    public float? DetectedFrameRate
    {
        get => _frameRate;
        private set => Set(ref _frameRate, value);
    }

    public bool IsPaused => _paused;

    /// <summary>Abre um ficheiro em <paramref name="startMs"/>. Lança <see cref="DllNotFoundException"/> se faltar o libmpv.</summary>
    public void Open(string url, long startMs, VideoFit fit)
    {
        Attach();
        _url = url;
        _session++;
        _attempt = 0;
        _lastFailure = null;
        _resumeAtMs = startMs;
        _resumePaused = false;
        _subtitlesChosen = false;
        _subtitlesOff = false;
        _fit = fit;
        PositionMs = startMs;
        DurationMs = null;
        DetectedFrameRate = null;
        AudioOptions = [];
        TextOptions = [];
        OtherTextOptions = [];
        Reopen();
        StartMonitor();
    }

    public void Retry()
    {
        _attempt = 0;
        Reopen();
    }

    public void TogglePause()
    {
        if (State is VodState.Failed or VodState.Ended || _player == null) return;
        _paused = !_paused;
        _player.Set("pause", _paused);
        if (_paused) SaveProgress();
        UpdateState();
    }

    public void Play()
    {
        if (_player == null) return;
        _paused = false;
        _player.Set("pause", false);
        UpdateState();
    }

    public void SeekTo(long targetMs)
    {
        if (_player == null) return;
        if (State == VodState.Ended)
        {
            // O mpv já fechou o ficheiro: volta a abrir na posição pedida.
            _resumeAtMs = targetMs;
            _resumePaused = false;
            Reopen();
        }
        else
        {
            _player.CommandAsync("seek", Seconds(targetMs), "absolute");
        }
        PositionMs = targetMs;
    }

    public void SetFit(VideoFit fit)
    {
        _fit = fit;
        ApplyFit();
    }

    public void SelectAudio(TrackOption option)
    {
        if (option.TrackId is not { } id || _player == null) return;
        _player.Set("aid", id.ToString(CultureInfo.InvariantCulture));
        ReadTracks();
    }

    public void SelectText(TrackOption option)
    {
        if (_player == null) return;
        _subtitlesOff = option.TrackId == null;
        _player.Set("sid", option.TrackId?.ToString(CultureInfo.InvariantCulture) ?? "no");
        ReadTracks();
    }

    /// <summary>Fecha a ligação e guarda a posição, por exemplo ao minimizar.</summary>
    public void Stop()
    {
        SaveProgress();
        if (_loaded && _player?.GetDouble("time-pos") is { } position) _resumeAtMs = (long)(position * 1000);
        _resumePaused = _paused;
        _session++;
        _entry = null;
        _loaded = false;
        _retry.Cancel();
        _monitor?.Stop();
        _player?.CommandAsync("stop");
    }

    /// <summary>Volta a abrir depois de <see cref="Stop"/>, na mesma posição.</summary>
    public void Resume()
    {
        if (_url == null) return;
        _session++;
        _attempt = 0;
        Reopen();
        StartMonitor();
    }

    /// <summary>Sai do player: guarda a posição e larga o mpv para o direto o poder usar.</summary>
    public void Dispose()
    {
        Stop();
        _url = null;
        Detach();
    }

    private void Attach()
    {
        if (_player != null) return;
        var player = host.Ensure();
        _player = player;
        player.PlaybackRestart += OnPlaybackRestart;
        player.EndFile += OnEndFile;
        player.PropertyChanged += OnProperty;
        NetworkState.Restored += OnNetworkRestored;
    }

    private void Detach()
    {
        if (_player == null) return;
        _player.PlaybackRestart -= OnPlaybackRestart;
        _player.EndFile -= OnEndFile;
        _player.PropertyChanged -= OnProperty;
        NetworkState.Restored -= OnNetworkRestored;
        _player.Set("pause", false);
        _player.Set("sid", "no");
        _player = null;
    }

    private void OnNetworkRestored()
    {
        if (State == VodState.Failed && _lastFailure == VodFailureKind.NoNetwork)
        {
            _attempt = 0;
            Reopen();
        }
    }

    private async void Reopen()
    {
        if (_url is not { } url || _player is not { } player) return;
        _retry.Cancel();
        _loaded = false;
        _entry = null;
        _pausedForCache = false;
        _paused = _resumePaused;
        Failure = null;
        State = _attempt == 0 ? VodState.Opening : VodState.Reconnecting;
        player.Set("cache", "yes");
        player.Set("cache-secs", 30.0);
        player.Set("demuxer-readahead-secs", 20.0);
        player.Set("demuxer-max-bytes", "200MiB");
        player.Set("demuxer-max-back-bytes", "50MiB");
        player.Set("cache-pause", "yes");
        player.Set("cache-pause-initial", "no");
        player.Set("cache-pause-wait", 1.0);
        player.Set("speed", 1.0);
        player.Set("pause", _paused);
        player.Set("aid", "auto");
        // Legendas: só as forçadas, até a app escolher as portuguesas. Nunca as "predefinidas" noutra língua.
        player.Set("sid", _subtitlesChosen && _subtitlesOff ? "no" : "auto");
        ApplyFit();
        var session = _session;
        var options = _resumeAtMs > 0 ? "start=" + Seconds(_resumeAtMs) : null;
        var entry = await player.LoadFileAsync(url, options);
        if (session != _session) return;
        _entry = entry;
    }

    private void ApplyFit()
    {
        if (_player is not { } player) return;
        switch (_fit)
        {
            case VideoFit.Fill:
                player.Set("keepaspect", true);
                player.Set("panscan", 1.0);
                break;
            case VideoFit.Stretch:
                player.Set("keepaspect", false);
                player.Set("panscan", 0.0);
                break;
            default:
                player.Set("keepaspect", true);
                player.Set("panscan", 0.0);
                break;
        }
    }

    private void OnPlaybackRestart()
    {
        if (_entry == null) return;
        if (!_loaded)
        {
            _loaded = true;
            _attempt = 0;
            _lastFailure = null;
            if (_player?.GetDouble("container-fps") is double fps and > 0) DetectedFrameRate = (float)fps;
            ReadTracks();
        }
        UpdateState();
    }

    private void OnProperty(string name, object? value)
    {
        if (_entry == null) return;
        switch (name)
        {
            case "paused-for-cache":
                _pausedForCache = value is true;
                UpdateState();
                break;
            case "track-list/count":
                ReadTracks();
                break;
        }
    }

    private void OnEndFile(EndFileInfo end)
    {
        if (_entry == null || end.EntryId != _entry) return;
        _entry = null;
        if (end.IsEof)
        {
            _loaded = false;
            State = VodState.Ended;
            if (DurationMs is { } duration)
            {
                PositionMs = duration;
                onSaveProgress(duration, duration);
            }
        }
        else if (end.IsError)
        {
            HandleFailure(end);
        }
    }

    private void UpdateState()
    {
        if (State is VodState.Failed or VodState.Ended) return;
        if (!_loaded) return;
        State = _pausedForCache ? VodState.Buffering : _paused ? VodState.Paused : VodState.Playing;
    }

    private async void HandleFailure(EndFileInfo end)
    {
        var session = _session;
        // A posição antes da falha, para a nova tentativa não recomeçar do início.
        if (PositionMs > 0) _resumeAtMs = PositionMs;
        _loaded = false;
        var error = await Probe(end);
        if (session != _session) return;
        var kind = VodFailurePolicy.Classify(error, NetworkState.HasNetwork());
        _lastFailure = kind;
        var delay = VodFailurePolicy.ShouldRetry(kind) ? RetryPolicy.DelayBefore(_attempt) : null;
        Diagnostics.Note(LogTag, $"vod {(delay == null ? "failed" : "retry")} attempt={_attempt} code={error.LogCode()}");
        if (delay == null)
        {
            Failure = FailureMessage(kind);
            State = VodState.Failed;
            return;
        }
        _attempt++;
        State = VodState.Reconnecting;
        _retry.Run(delay.Value, () =>
        {
            if (session == _session) Reopen();
        });
    }

    /// <summary>O mpv não diz o código HTTP. Um pedido à parte, só pelos cabeçalhos, descobre-o.</summary>
    private async Task<PlaybackError> Probe(EndFileInfo end)
    {
        var unsupported = end.Error == MpvNative.ErrorUnknownFormat;
        var code = unsupported ? "DEMUX" : $"MPV{end.Error.ToString(CultureInfo.InvariantCulture)}";
        if (unsupported || _url is not { } url) return new PlaybackError(code, FormatUnsupported: unsupported);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.IsSuccessStatusCode
                ? new PlaybackError(code)
                : new PlaybackError("HTTP", (int)response.StatusCode);
        }
        catch (HttpRequestException)
        {
            return new PlaybackError("CONNECT", ConnectionFailed: true);
        }
        catch (TaskCanceledException)
        {
            return new PlaybackError("TIMEOUT", ConnectionFailed: true);
        }
    }

    private static string FailureMessage(VodFailureKind kind) => kind switch
    {
        VodFailureKind.NoNetwork => Strings.Get("play_no_network"),
        VodFailureKind.ServerUnreachable => Strings.Get("play_server_down"),
        VodFailureKind.Refused => Strings.Get("vod_refused"),
        VodFailureKind.UnsupportedFormat => Strings.Get("vod_unsupported"),
        _ => Strings.Get("vod_unavailable"),
    };

    private void StartMonitor()
    {
        if (_monitor == null)
        {
            _monitor = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MonitorIntervalMs) };
            _monitor.Tick += (_, _) => Sample();
        }
        _monitor.Start();
    }

    private void Sample()
    {
        if (!_loaded || _player is not { } player) return;
        if (player.GetDouble("time-pos") is { } position) PositionMs = (long)(position * 1000);
        if (player.GetDouble("duration") is double duration and > 0) DurationMs = (long)(duration * 1000);
        if (State == VodState.Playing && _clock.ElapsedMilliseconds - _lastSaveAt >= SaveIntervalMs) SaveProgress();
    }

    private void SaveProgress()
    {
        if (DurationMs is not { } duration || !_loaded) return;
        _lastSaveAt = _clock.ElapsedMilliseconds;
        onSaveProgress(PositionMs, duration);
    }

    private void ReadTracks()
    {
        if (_player is not { } player) return;
        var tracks = MpvTracks.Parse(player.GetString("track-list"));
        AudioOptions = tracks.Where(t => t.Type == "audio").Select(t => Option(t, audio: true)).ToList();
        var text = tracks.Where(t => t.Type == "sub").Select(t => Option(t, audio: false)).ToList();
        if (_subtitlesOff) text = text.Select(t => t with { Selected = false }).ToList();
        if (!_subtitlesChosen && text.Count > 0 && _loaded)
        {
            _subtitlesChosen = true;
            var best = TrackLanguages.PreferredSubtitle(text);
            if (best is { Selected: false, TrackId: { } id })
            {
                player.Set("sid", id.ToString(CultureInfo.InvariantCulture));
                text = text.Select(t => t with { Selected = t.TrackId == id }).ToList();
            }
        }
        var main = text.Where(t => t.Language != TrackLanguage.Other)
            .OrderBy(t => t.Language)
            .ThenBy(t => t.Forced)
            .ToList();
        TextOptions = text.Count == 0
            ? []
            : [new TrackOption(Strings.Get("subtitles_off"), null, _subtitlesOff || text.All(t => !t.Selected)), .. main];
        OtherTextOptions = text.Where(t => t.Language == TrackLanguage.Other).ToList();
    }

    /// <summary>Nome da faixa: o do ficheiro, ou a língua, mais os canais de áudio e se as legendas são forçadas.</summary>
    private static TrackOption Option(MpvTrack track, bool audio)
    {
        var language = TrackLanguages.Of(track.Language, track.Title);
        var fileName = track.Title ?? LanguageNames.Of(track.Language)
            ?? Strings.Get(audio ? "track_audio" : "track_subtitles");
        var label = TrackLanguages.DisplayName(language, fileName, Strings.Get("lang_portuguese"), Strings.Get("lang_brazilian"));
        var extra = audio switch
        {
            true when track.Channels >= 8 => " 7.1",
            true when track.Channels >= 6 => " 5.1",
            false when track.Forced => $" ({Strings.Get("track_forced")})",
            _ => "",
        };
        return new TrackOption(label + extra, track.Id, track.Selected, language, track.Forced);
    }

    private static string Seconds(long ms) => (ms / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
}
