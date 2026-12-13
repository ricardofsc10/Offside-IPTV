using System.Diagnostics;
using System.Globalization;
using System.Net;
using Offside.App.Mpv;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Diagnostics;
using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Text;
using Offside.Core.Xtream;

namespace Offside.App.Player;

public enum PlaybackState { Opening, Playing, Reconnecting, Failed }

public sealed record AudioOption(string Label, long TrackId, bool Selected);

/// <summary>
/// Controla a reprodução de um canal: formato, tentativas, recuperação de paragens, redução do
/// atraso e estatísticas. É a mesma lógica da app Android, sobre o mpv. Só se usa na thread da
/// interface. Nunca regista URLs, porque contêm as credenciais.
/// </summary>
public sealed class LivePlayback : Observable, IDisposable
{
    private const string LogTag = "OffsideStats";
    private const long MonitorIntervalMs = 500;
    private const long FirstFrameTimeoutMs = 8_000;
    private const long FpsWindowMs = 2_000;
    private const long LogIntervalMs = 10_000;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    private readonly MpvHost _host;
    private readonly HttpClient _http;
    private readonly XtreamClient _client;
    private readonly XtreamCredentials _credentials;
    private readonly PlayerSettings _settings;
    private readonly LatencyProfile _latency;
    private readonly IReadOnlyList<StreamFormat> _formats;
    private readonly Later _retry = new();
    private readonly Later _stallWatch = new();
    private readonly Later _firstFrameWatch = new();
    private readonly System.Windows.Threading.DispatcherTimer _monitor;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private MpvPlayer? _player;
    private SessionRecorder? _recorder;
    private long _recorderStartedAt;
    private long? _streamId;
    // Muda a cada canal aberto ou fechado. Uma resposta que chegue tarde não pode cobrir outro canal.
    private int _session;
    private int _attempt;
    private long _openedAt;
    private long? _entry;
    private bool _hasFirstFrame;
    private bool _pausedForCache;
    // Se a última tentativa chegou a receber dados do servidor. Escrito na thread do mpv.
    private volatile bool _receivedData;
    // O erro HTTP ou de ligação da última abertura. Escrito na thread do mpv.
    private volatile PlaybackError? _openError;
    private FrameRateDetector _frameRates = new();
    private bool _slowing;
    private long _sampleAt;
    private long _lastLogAt;
    private int _droppedBase;

    private PlaybackState _state = PlaybackState.Opening;
    private string? _failure;
    private PlaybackStats _stats = new();
    private IReadOnlyList<AudioOption> _audio = [];
    private float? _frameRate;

    public LivePlayback(
        MpvHost host,
        HttpClient http,
        XtreamClient client,
        XtreamCredentials credentials,
        IReadOnlyList<string> allowedFormats,
        PlayerSettings settings)
    {
        _host = host;
        _http = http;
        _client = client;
        _credentials = credentials;
        _settings = settings;
        _latency = settings.Latency.Profile();
        _formats = StreamPlan.Formats(allowedFormats, settings.Format);
        _monitor = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MonitorIntervalMs) };
        _monitor.Tick += (_, _) => Sample();
        NetworkState.Restored += OnNetworkRestored;
    }

    public PlaybackState State
    {
        get => _state;
        private set => Set(ref _state, value);
    }

    /// <summary>A mensagem a mostrar quando <see cref="State"/> é <see cref="PlaybackState.Failed"/>.</summary>
    public string? Failure
    {
        get => _failure;
        private set => Set(ref _failure, value);
    }

    public PlaybackStats Stats
    {
        get => _stats;
        private set => Set(ref _stats, value);
    }

    public IReadOnlyList<AudioOption> AudioOptions
    {
        get => _audio;
        private set => Set(ref _audio, value);
    }

    /// <summary>Taxa de imagens do canal atual, quando já se conhece.</summary>
    public float? DetectedFrameRate
    {
        get => _frameRate;
        private set => Set(ref _frameRate, value);
    }

    private long Now => _clock.ElapsedMilliseconds;

    /// <summary>
    /// Fecha a ligação anterior antes de abrir a nova, por causa do limite de ligações da conta.
    /// Lança <see cref="DllNotFoundException"/> se faltar o libmpv.
    /// </summary>
    public void Play(long streamId)
    {
        FinishSession();
        Attach();
        _recorderStartedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _recorder = new SessionRecorder(
            SessionPolicy.ChannelKey(streamId),
            _settings.Latency.ToString().ToUpperInvariant(),
            _recorderStartedAt,
            () => Now);
        _streamId = streamId;
        _session++;
        _attempt = 0;
        DetectedFrameRate = null;
        _frameRates = new FrameRateDetector();
        Stats = new PlaybackStats();
        AudioOptions = [];
        Failure = null;
        State = PlaybackState.Opening;
        Open();
        _monitor.Start();
    }

    public void Retry()
    {
        if (_streamId is { } id) Play(id);
    }

    public void Stop()
    {
        FinishSession();
        _streamId = null;
        _session++;
        _entry = null;
        _retry.Cancel();
        _stallWatch.Cancel();
        _firstFrameWatch.Cancel();
        _monitor.Stop();
        if (_player != null)
        {
            _player.CommandAsync("stop");
            _player.Set("speed", 1.0);
        }
        Detach();
    }

    public void Dispose()
    {
        Stop();
        NetworkState.Restored -= OnNetworkRestored;
    }

    public void SelectAudio(AudioOption option)
    {
        _player?.Set("aid", option.TrackId.ToString(CultureInfo.InvariantCulture));
        AudioOptions = AudioOptions.Select(o => o with { Selected = o.TrackId == option.TrackId }).ToList();
    }

    private void Attach()
    {
        if (_player != null) return;
        var player = _host.Ensure();
        _player = player;
        player.PlaybackRestart += OnPlaybackRestart;
        player.EndFile += OnEndFile;
        player.PropertyChanged += OnProperty;
    }

    private void Detach()
    {
        if (_player == null) return;
        _player.PlaybackRestart -= OnPlaybackRestart;
        _player.EndFile -= OnEndFile;
        _player.PropertyChanged -= OnProperty;
        _player = null;
    }

    private void OnNetworkRestored()
    {
        if (State == PlaybackState.Failed) RestartCurrent();
    }

    private void RestartCurrent()
    {
        if (_streamId == null) return;
        _attempt = 0;
        Failure = null;
        State = PlaybackState.Reconnecting;
        Open();
    }

    private async void Open()
    {
        if (_streamId is not { } id || _player is not { } player) return;
        _retry.Cancel();
        _stallWatch.Cancel();
        _firstFrameWatch.Cancel();
        _hasFirstFrame = false;
        _pausedForCache = false;
        _receivedData = false;
        _openError = null;
        _entry = null;
        SetSlowing(false);
        var format = _formats[RetryPolicy.FormatIndexFor(_attempt) % _formats.Count];
        Stats = Stats with { Format = format };
        _droppedBase = Stats.DroppedFrames;
        _recorder?.OnOpen(format.Code());

        ApplyLiveOptions(player);
        var url = _client.StreamUrl(_credentials, id, format);
        var target = format == StreamFormat.MpegTs ? _host.RegisterStream(cancel => OpenLive(url, cancel)) : url;
        var session = _session;
        var attempt = _attempt;
        _openedAt = Now;
        // Já se sabe que é MPEG-TS: o FFmpeg não precisa de adivinhar e analisa menos antes de começar.
        var options = format == StreamFormat.MpegTs
            ? "demuxer-lavf-format=mpegts,demuxer-lavf-probesize=1000000,demuxer-lavf-analyzeduration=1"
            : null;
        var entry = await player.LoadFileAsync(target, options);
        if (session != _session || attempt != _attempt) return;
        _entry = entry;
        // Um canal pode enviar dados sem nunca mostrar imagem, e sem isto ficava preso em "A abrir".
        _firstFrameWatch.Run(FirstFrameTimeoutMs, () =>
        {
            if (_hasFirstFrame) return;
            _receivedData = _receivedData || (_player?.GetDouble("demuxer-cache-duration") ?? 0) > 0;
            HandleFailure(null);
        });
    }

    /// <summary>As opções do mpv para direto. Valem para o ficheiro aberto a seguir.</summary>
    private void ApplyLiveOptions(MpvPlayer player)
    {
        var maxSeconds = _latency.MaxBufferMs / 1000.0;
        player.Set("cache", "yes");
        player.Set("cache-secs", maxSeconds);
        player.Set("demuxer-readahead-secs", maxSeconds);
        player.Set("demuxer-max-bytes", "64MiB");
        player.Set("demuxer-max-back-bytes", "0");
        // Só começa a tocar com o buffer inicial, e depois de uma paragem espera pelo de recuperação.
        player.Set("cache-pause", "yes");
        player.Set("cache-pause-initial", "yes");
        player.Set("cache-pause-wait", _latency.StartBufferMs / 1000.0);
        player.Set("start", "none");
        player.Set("pause", false);
        player.Set("speed", 1.0);
        player.Set("aid", "auto");
        player.Set("sid", "no");
        player.Set("keepaspect", true);
        player.Set("panscan", 0.0);
    }

    /// <summary>
    /// Abre o MPEG-TS na thread do mpv. Os bytes passam pela app para saltar o atraso do servidor,
    /// como na TV, e para saber o código HTTP quando o servidor recusa.
    /// </summary>
    private Stream? OpenLive(string url, CancellationToken cancel)
    {
        var keepBytes = _latency.KeepBytes;
        HttpResponseMessage? response = null;
        try
        {
            using var headers = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            headers.CancelAfter(ConnectTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            response = _http.Send(request, HttpCompletionOption.ResponseHeadersRead, headers.Token);
            if (!response.IsSuccessStatusCode)
            {
                _openError = new PlaybackError("HTTP", (int)response.StatusCode);
                response.Dispose();
                return null;
            }
            var body = response.Content.ReadAsStream(cancel);
            var timed = new BlockingReadStream(body, ReadTimeout, response, () => _receivedData = true);
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            return new LiveEdgeStream(
                timed,
                keepBytes,
                () => Now,
                report => Diagnostics.Note(LogTag, $"skip readBytes={report.ReadBytes} keptBytes={report.KeptBytes} elapsedMs={report.ElapsedMs}"),
                report => dispatcher.BeginInvoke(() => _recorder?.OnFlow(report)));
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            response?.Dispose();
            _openError = new PlaybackError("TIMEOUT", ConnectionFailed: true);
            return null;
        }
        catch (HttpRequestException e)
        {
            response?.Dispose();
            _openError = e.StatusCode is { } code
                ? new PlaybackError("HTTP", (int)code)
                : new PlaybackError("CONNECT", ConnectionFailed: true);
            return null;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException)
        {
            response?.Dispose();
            _openError ??= new PlaybackError("CONNECT", ConnectionFailed: true);
            return null;
        }
    }

    private void OnPlaybackRestart()
    {
        if (_streamId == null || _entry == null || _hasFirstFrame) return;
        _hasFirstFrame = true;
        _firstFrameWatch.Cancel();
        _attempt = 0;
        State = PlaybackState.Playing;
        Stats = Stats with { FirstFrameMs = Now - _openedAt };
        _recorder?.OnFirstFrame();
        _sampleAt = Now;
        // Depois da primeira imagem, uma paragem só recomeça com o buffer de recuperação.
        _player?.Set("cache-pause-wait", _latency.RebufferMs / 1000.0);
        ReadTracks();
    }

    private void OnProperty(string name, object? value)
    {
        if (_streamId == null) return;
        switch (name)
        {
            case "paused-for-cache":
                var paused = value is true;
                if (paused == _pausedForCache) return;
                _pausedForCache = paused;
                if (paused && _hasFirstFrame)
                {
                    OnStall();
                }
                else if (!paused)
                {
                    _stallWatch.Cancel();
                    _recorder?.OnStallEnded();
                    if (_hasFirstFrame) State = PlaybackState.Playing;
                }
                break;
            case "track-list/count":
                ReadTracks();
                break;
        }
    }

    private void OnEndFile(EndFileInfo end)
    {
        if (_streamId == null || _entry == null || end.EntryId != _entry) return;
        _entry = null;
        if (end.IsEof)
        {
            // O servidor fechou a ligação: voltar a ligar regressa ao ponto mais recente.
            if (_hasFirstFrame) Reconnect();
            else HandleFailure(OpenErrorOr(end));
        }
        else if (end.IsError)
        {
            HandleFailure(OpenErrorOr(end));
        }
    }

    private PlaybackError OpenErrorOr(EndFileInfo end) =>
        _openError ?? new PlaybackError(
            end.Error == MpvNative.ErrorUnknownFormat ? "DEMUX" : $"MPV{end.Error.ToString(CultureInfo.InvariantCulture)}",
            FormatUnsupported: end.Error == MpvNative.ErrorUnknownFormat);

    private void OnStall()
    {
        Stats = Stats with { Rebuffers = Stats.Rebuffers + 1 };
        _recorder?.OnStallStarted(BufferedMs());
        // Continuar atrasa o direto. Voltar a ligar regressa ao ponto mais recente.
        _stallWatch.Run(_latency.StallReconnectMs, Reconnect);
    }

    private void Reconnect()
    {
        Stats = Stats with { Reconnects = Stats.Reconnects + 1 };
        _recorder?.OnReconnect();
        State = PlaybackState.Reconnecting;
        Open();
    }

    private async void HandleFailure(PlaybackError? error)
    {
        // Esta tentativa acabou. Os vigias dela não podem disparar depois e gastar outra tentativa.
        _firstFrameWatch.Cancel();
        _stallWatch.Cancel();
        _retry.Cancel();
        _entry = null;
        if (error != null && Stats.Format == StreamFormat.Hls && error.HttpCode == null)
        {
            // O mpv não diz o código HTTP do HLS. Um pedido à parte descobre-o.
            var session = _session;
            error = await ProbeHls(error);
            if (session != _session) return;
        }
        var delay = RetryPolicy.DelayBefore(_attempt);
        if (delay == null)
        {
            Fail(error);
            return;
        }
        var code = error?.LogCode() ?? "NO_FIRST_FRAME";
        Diagnostics.Note(LogTag, $"retry attempt={_attempt} format={Stats.Format?.Code()} code={code}");
        _recorder?.OnRetry(code);
        _attempt++;
        State = PlaybackState.Reconnecting;
        _retry.Run(delay.Value, Open);
    }

    private async Task<PlaybackError> ProbeHls(PlaybackError error)
    {
        if (_streamId is not { } id) return error;
        try
        {
            using var timeout = new CancellationTokenSource(ConnectTimeout);
            using var response = await _http.GetAsync(
                _client.StreamUrl(_credentials, id, StreamFormat.Hls), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.IsSuccessStatusCode ? error : error with { Code = "HTTP", HttpCode = (int)response.StatusCode };
        }
        catch (HttpRequestException)
        {
            return error with { Code = "CONNECT", ConnectionFailed = true };
        }
        catch (TaskCanceledException)
        {
            return error with { Code = "TIMEOUT", ConnectionFailed = true };
        }
    }

    private async void Fail(PlaybackError? error)
    {
        var code = error?.LogCode() ?? "NO_FIRST_FRAME";
        Diagnostics.Note(LogTag, $"failed code={code}");
        _recorder?.OnFailed(code);
        _player?.CommandAsync("stop");
        var network = NetworkState.HasNetwork();
        var kind = error != null
            ? FailureClassifier.Classify(error, network)
            : FailureClassifier.ClassifyNoImage(network, _receivedData);
        var session = _session;
        var message = await FailureMessage(kind);
        if (session != _session) return;
        Failure = message;
        State = PlaybackState.Failed;
    }

    private async Task<string> FailureMessage(FailureKind kind)
    {
        switch (kind)
        {
            case FailureKind.NoNetwork:
                return Strings.Get("play_no_network");
            case FailureKind.ServerUnreachable:
                return Strings.Get("play_server_down");
            case FailureKind.Unavailable:
                return Strings.Get("live_unavailable");
        }
        try
        {
            var account = await _client.LoginAsync(_credentials);
            if (account is { ActiveConnections: { } active, MaxConnections: { } max } && active >= max)
            {
                return Strings.Get("live_limit", active, max);
            }
            return Strings.Get("live_refused");
        }
        catch (XtreamException.InvalidCredentials)
        {
            return Strings.Get("err_credentials");
        }
        catch (XtreamException.AccountInactive e)
        {
            return Strings.Get("err_inactive", e.Status);
        }
        catch (XtreamException)
        {
            return Strings.Get("live_refused");
        }
    }

    private long BufferedMs() => (long)((_player?.GetDouble("demuxer-cache-duration") ?? 0) * 1000);

    private void Sample()
    {
        if (_player is not { } player || _streamId == null) return;
        var buffered = BufferedMs();
        var dropped = (int)((player.GetLong("frame-drop-count") ?? 0) + (player.GetLong("decoder-frame-drop-count") ?? 0));
        var next = Stats with
        {
            Width = (int?)player.GetLong("video-params/w"),
            Height = (int?)player.GetLong("video-params/h"),
            Codec = player.GetString("video-format"),
            BufferedMs = buffered,
            DroppedFrames = _droppedBase + dropped,
        };
        var now = Now;
        var playing = _hasFirstFrame && !_pausedForCache;
        if (_hasFirstFrame && now - _sampleAt >= FpsWindowMs)
        {
            var seconds = (now - _sampleAt) / 1000f;
            var fps = (float?)player.GetDouble("estimated-vf-fps");
            next = next with { Fps = fps };
            // O mpv mede a taxa pelas marcas de tempo das imagens que saem do descodificador.
            if (DetectedFrameRate == null && playing && fps is > 0)
            {
                var detected = _frameRates.Add((int)MathF.Round(fps.Value * seconds), seconds, 1f);
                if (detected != null)
                {
                    DetectedFrameRate = detected;
                    Diagnostics.Note(LogTag, string.Create(CultureInfo.InvariantCulture, $"frameRate detected={detected}"));
                }
            }
            _sampleAt = now;
        }
        if (playing)
        {
            var slow = BufferRecovery.ShouldSlow(buffered, _slowing, _latency.MaxBufferMs);
            if (slow != _slowing)
            {
                if (slow) next = next with { Slowdowns = next.Slowdowns + 1 };
                SetSlowing(slow);
                Diagnostics.Note(LogTag, $"speed slow={slow} bufferedMs={buffered}");
                _recorder?.OnSlow(slow, buffered);
            }
        }
        Stats = next;
        _recorder?.OnSample(buffered, playing, _slowing);
        if (_hasFirstFrame && now - _lastLogAt >= LogIntervalMs)
        {
            _lastLogAt = now;
            Diagnostics.Note(LogTag, next.LogLine());
        }
    }

    private void ReadTracks()
    {
        if (_player is not { } player) return;
        var audio = MpvTracks.Parse(player.GetString("track-list")).Where(t => t.Type == "audio").ToList();
        AudioOptions = audio
            .Select((track, index) => new AudioOption(
                track.Title ?? LanguageNames.Of(track.Language) ?? Strings.Get("track_n", index + 1),
                track.Id,
                track.Selected))
            .ToList();
    }

    /// <summary>Guarda o resumo do canal que estava a dar, se foi visto tempo suficiente.</summary>
    private void FinishSession()
    {
        var current = _recorder;
        if (current == null) return;
        _recorder = null;
        var summary = current.Finish(Stats);
        if (summary == null || !Diagnostics.Enabled) return;
        var startedAt = _recorderStartedAt;
        _ = Task.Run(() =>
        {
            try
            {
                Diagnostics.Sessions.Save(summary, startedAt);
            }
            catch (IOException)
            {
                // Sem espaço ou sem acesso: perde-se este resumo.
            }
        });
    }

    private void SetSlowing(bool slow)
    {
        _slowing = slow;
        _player?.Set("speed", slow ? (double)BufferRecovery.SlowSpeed : 1.0);
    }
}
