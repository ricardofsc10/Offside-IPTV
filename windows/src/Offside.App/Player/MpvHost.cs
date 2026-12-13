using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Threading;
using Offside.App.Mpv;
using Offside.App.Win32;
using Offside.Core.Settings;

namespace Offside.App.Player;

/// <summary>
/// O único mpv da app, criado da primeira vez que algo toca. Mudar de canal ou passar do direto
/// para um filme reaproveita-o, como o ExoPlayer na TV: o descodificador e a janela já estão prontos.
/// </summary>
public sealed class MpvHost : IDisposable
{
    /// <summary>
    /// O mesmo User-Agent da app Android (o do OkHttp). Alguns painéis Xtream recusam clientes que
    /// não conhecem, e assim o PC é tratado como a TV que já funciona.
    /// </summary>
    public const string UserAgent = "okhttp/5.5.1";

    private readonly VideoHost _host;
    private readonly Dispatcher _dispatcher;
    private readonly Func<PlayerSettings> _settings;
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Stream?>> _streams = new();
    private long _nextStream;

    public MpvHost(VideoHost host, Dispatcher dispatcher, Func<PlayerSettings> settings)
    {
        _host = host;
        _dispatcher = dispatcher;
        _settings = settings;
        (Gpu, GpuName) = GpuInfo.Detect();
        GameDetector.Changed += ApplyGameMode;
    }

    public GpuVendor Gpu { get; }
    public string GpuName { get; }
    public MpvPlayer? Player { get; private set; }

    /// <summary>Lança <see cref="DllNotFoundException"/> se faltar o libmpv-2.dll.</summary>
    public MpvPlayer Ensure()
    {
        if (Player is { IsAlive: true } existing) return existing;
        if (_host.VideoHandle == IntPtr.Zero) throw new InvalidOperationException("video window not ready");
        MpvPlayer player;
        try
        {
            player = MpvPlayer.Create(_host.VideoHandle, Options(_settings()), _dispatcher);
        }
        catch (Exception e) when (e is BadImageFormatException or EntryPointNotFoundException)
        {
            // Um libmpv de 32 bits ou antigo de mais: para quem vê, é o mesmo que faltar.
            throw new DllNotFoundException("libmpv-2.dll unusable", e);
        }
        player.RegisterStreamProtocol("offside", OpenStream);
        // Observadas uma só vez: o direto e os filmes recebem-nas pelo mesmo evento.
        player.Observe("paused-for-cache", MpvNative.FormatFlag);
        player.Observe("track-list/count", MpvNative.FormatInt64);
        player.Observe("eof-reached", MpvNative.FormatFlag);
        Player = player;
        ApplyGameMode();
        return player;
    }

    /// <summary>Um URI que o mpv abre através de <paramref name="open"/>. Só serve uma vez.</summary>
    public string RegisterStream(Func<CancellationToken, Stream?> open)
    {
        var id = Interlocked.Increment(ref _nextStream).ToString(CultureInfo.InvariantCulture);
        _streams[id] = open;
        return $"offside://live/{id}";
    }

    private Stream? OpenStream(string uri, CancellationToken cancel)
    {
        var id = uri[(uri.LastIndexOf('/') + 1)..];
        return _streams.TryRemove(id, out var open) ? open(cancel) : null;
    }

    /// <summary>
    /// O desenho mais simples do mpv (o perfil "fast"), para quando um jogo ocupa a placa: menos
    /// trabalho por imagem, e cada imagem espera menos atrás do jogo. A descodificação já corre na
    /// parte da placa dedicada ao vídeo, que o jogo não usa.
    /// </summary>
    private static readonly string[] LightRendering =
    [
        "scale=bilinear", "dscale=bilinear", "cscale=bilinear", "dither=no", "correct-downscaling=no",
        "linear-downscaling=no", "sigmoid-upscaling=no", "hdr-compute-peak=no", "deband=no",
    ];

    /// <summary>Os valores de antes do jogo, para voltar a eles quando o jogo fecha.</summary>
    private Dictionary<string, string>? _beforeGame;

    private void ApplyGameMode()
    {
        if (Player is not { IsAlive: true } player) return;
        if (GameDetector.Active && _beforeGame == null)
        {
            var before = new Dictionary<string, string>();
            foreach (var option in LightRendering)
            {
                var (name, value) = Split(option);
                if (player.GetString(name) is { } current) before[name] = current;
                player.Set(name, value);
            }
            _beforeGame = before;
        }
        else if (!GameDetector.Active && _beforeGame is { } previous)
        {
            foreach (var (name, value) in previous) player.Set(name, value);
            _beforeGame = null;
        }
    }

    private static (string Name, string Value) Split(string option)
    {
        var equals = option.IndexOf('=');
        return (option[..equals], option[(equals + 1)..]);
    }

    /// <summary>A descodificação por hardware muda sem reiniciar o mpv.</summary>
    public void ApplyHardwareDecoding(bool enabled) => Player?.Set("hwdec", HwDec(enabled));

    private static string HwDec(bool enabled) => enabled ? "d3d11va,auto-safe" : "no";

    private IEnumerable<KeyValuePair<string, string>> Options(PlayerSettings settings)
    {
        var options = new List<KeyValuePair<string, string>>
        {
            // Direct3D 11 do princípio ao fim: o vídeo descodificado na placa nunca passa pela CPU.
            new("vo", "gpu-next"),
            new("gpu-api", "d3d11"),
            new("hwdec", HwDec(settings.HardwareDecoding)),
            // Menos imagens em fila na placa: o direto chega ao ecrã mais cedo.
            new("swapchain-depth", "2"),
            new("d3d11-sync-interval", "1"),
            new("video-sync", "audio"),
            new("idle", "yes"),
            new("keep-open", "no"),
            new("force-window", "yes"),
            // A app trata do teclado, do rato e dos menus. O mpv só desenha.
            new("input-default-bindings", "no"),
            new("input-vo-keyboard", "no"),
            new("input-cursor", "no"),
            new("cursor-autohide", "no"),
            new("osc", "no"),
            new("osd-level", "0"),
            new("osd-bar", "no"),
            // Sem ficheiros de configuração nem registos: os registos do mpv citam os URLs.
            new("config", "no"),
            new("load-scripts", "no"),
            new("ytdl", "no"),
            new("terminal", "no"),
            new("msg-level", "all=no"),
            new("user-agent", UserAgent),
            new("network-timeout", "10"),
            new("audio-client-name", "Offside IPTV"),
            new("volume", settings.Volume.ToString(CultureInfo.InvariantCulture)),
            new("volume-max", "150"),
            // Legendas: só as escolhidas ou as forçadas, nunca as "predefinidas" noutra língua.
            new("slang", ""),
            new("subs-fallback", "no"),
            new("subs-fallback-forced", "yes"),
            new("sub-font-size", "44"),
            new("sub-border-size", "2.5"),
            new("sub-shadow-offset", "1"),
            new("sub-margin-y", "48"),
        };
        // Numa gráfica integrada da Intel, os filtros de escala mais simples poupam a placa e a bateria.
        if (Gpu == GpuVendor.Intel) options.Add(new("profile", "fast"));
        return options;
    }

    public void Dispose()
    {
        GameDetector.Changed -= ApplyGameMode;
        _beforeGame = null;
        Player?.Dispose();
        Player = null;
    }
}
