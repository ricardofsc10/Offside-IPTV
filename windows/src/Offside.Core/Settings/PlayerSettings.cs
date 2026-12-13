namespace Offside.Core.Settings;

public enum LatencyMode { Minimum, Balanced, Stable }

/// <summary>
/// <see cref="KeepBytes"/> é quanto fica do conteúdo que o servidor tem em atraso, ao abrir em MPEG-TS. Com
/// zero, nada é descartado. Bytes e não segundos, porque o débito do canal só se conhece depois de abrir.
/// </summary>
public sealed record LatencyProfile(int KeepBytes, int MaxBufferMs, int StartBufferMs, int RebufferMs, long StallReconnectMs);

public static class LatencyModes
{
    private static readonly LatencyProfile MinimumProfile = new(3_000_000, 6_000, 1_500, 2_500, 4_000);
    private static readonly LatencyProfile BalancedProfile = new(6_000_000, 8_000, 2_000, 3_000, 6_000);
    private static readonly LatencyProfile StableProfile = new(0, 12_000, 2_500, 4_000, 10_000);

    public static LatencyProfile Profile(this LatencyMode mode) => mode switch
    {
        LatencyMode.Balanced => BalancedProfile,
        LatencyMode.Stable => StableProfile,
        _ => MinimumProfile,
    };
}

public enum FrameRateMode { Always, OnlyIfSeamless }

/// <summary>Como a imagem dos filmes e séries ocupa o ecrã.</summary>
public enum VideoFit
{
    /// <summary>A imagem inteira, com barras pretas se o formato não for o do ecrã.</summary>
    Fit,

    /// <summary>Ocupa o ecrã todo e corta o que sobra, sem deformar.</summary>
    Fill,

    /// <summary>Ocupa o ecrã todo e deforma a imagem.</summary>
    Stretch,
}

/// <summary>Quando as estatísticas do leitor aparecem por cima da imagem.</summary>
public enum StatsMode
{
    Off,

    /// <summary>Com o banner do canal, ao abrir ou mudar de canal, e uns segundos depois da primeira imagem.</summary>
    OnZap,

    /// <summary>Sempre no ecrã, para analisar um stream.</summary>
    Always,
}

public enum FormatPreference { Automatic, MpegTs, Hls }

/// <param name="HardwareDecoding">Descodificar o vídeo na placa gráfica. Substitui o <c>tunneling</c> da app Android.</param>
/// <param name="Diagnostics">Guarda neste computador dados técnicos para o relatório de diagnóstico. Só com o consentimento do utilizador.</param>
/// <param name="Language">A língua da app; <c>null</c> segue a do Windows.</param>
/// <param name="Volume">De 0 a 100.</param>
public sealed record PlayerSettings(
    LatencyMode Latency = LatencyMode.Minimum,
    FrameRateMode FrameRate = FrameRateMode.Always,
    FormatPreference Format = FormatPreference.Automatic,
    bool HardwareDecoding = true,
    StatsMode Stats = StatsMode.Off,
    VideoFit VideoFit = VideoFit.Fit,
    bool Diagnostics = false,
    string? Language = null,
    int Volume = 100);
