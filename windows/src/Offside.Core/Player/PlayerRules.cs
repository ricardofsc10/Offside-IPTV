using Offside.Core.Settings;
using Offside.Core.Xtream;

namespace Offside.Core.Player;

/// <summary>Ordem pela qual os formatos são tentados. MPEG-TS arranca mais depressa e por isso vem primeiro.</summary>
public static class StreamPlan
{
    private static readonly StreamFormat[] All = [StreamFormat.MpegTs, StreamFormat.Hls];

    public static IReadOnlyList<StreamFormat> Formats(IReadOnlyList<string> allowed, FormatPreference preference)
    {
        switch (preference)
        {
            case FormatPreference.MpegTs:
                return [StreamFormat.MpegTs];
            case FormatPreference.Hls:
                return [StreamFormat.Hls];
            default:
                var formats = All.Where(f => allowed.Count == 0 || allowed.Contains(f.Extension())).ToList();
                return formats.Count > 0 ? formats : [StreamFormat.MpegTs];
        }
    }
}

public static class RetryPolicy
{
    private static readonly long[] DelaysMs = [1_000L, 2_000L, 4_000L];

    /// <summary>Espera antes da tentativa seguinte, ou <c>null</c> se já não houver mais tentativas.</summary>
    public static long? DelayBefore(int attempt) =>
        attempt >= 0 && attempt < DelaysMs.Length ? DelaysMs[attempt] : null;

    /// <summary>
    /// Só muda de formato na última tentativa. Uma falha passageira, como o limite de ligações
    /// durante o zapping, não pode trocar MPEG-TS por HLS, que dá mais atraso.
    /// </summary>
    public static int FormatIndexFor(int attempt) => attempt >= DelaysMs.Length ? 1 : 0;

    /// <summary>
    /// Na primeira tentativa, a imagem só começa numa imagem completa, para não mostrar blocos.
    /// Se falhar, aceita outros pontos de entrada, porque alguns canais nunca enviam imagens completas.
    /// </summary>
    public static bool AllowPartialKeyframes(int attempt) => attempt > 0;
}

public enum FailureKind { NoNetwork, ServerUnreachable, Refused, Unavailable }

/// <summary>
/// Um erro do leitor, já traduzido do mpv. <paramref name="Code"/> é um código curto e fixo para os
/// registos ("HTTP", "CONNECT", "TIMEOUT", "DEMUX", "NO_FIRST_FRAME", "EOF"), nunca um URL.
/// </summary>
public sealed record PlaybackError(
    string Code,
    int? HttpCode = null,
    bool ConnectionFailed = false,
    bool FormatUnsupported = false)
{
    /// <summary>Para os registos e as sessões: o código e, se houver, o HTTP.</summary>
    public string LogCode() => HttpCode is { } http ? $"{Code} http={http}" : Code;
}

public static class FailureClassifier
{
    // Os servidores Xtream usam estes códigos para contas recusadas e para o limite de ligações.
    private static readonly HashSet<int> RefusedHttp = [401, 403, 429, 456, 458, 509];

    /// <summary>
    /// <paramref name="hasNetwork"/> vem do estado da rede do computador. O erro do leitor não
    /// distingue a falta de internet de um servidor em baixo.
    /// </summary>
    public static FailureKind Classify(PlaybackError error, bool hasNetwork)
    {
        if (!hasNetwork) return FailureKind.NoNetwork;
        if (error.HttpCode is { } http && RefusedHttp.Contains(http)) return FailureKind.Refused;
        if (error.ConnectionFailed) return FailureKind.ServerUnreachable;
        return FailureKind.Unavailable;
    }

    /// <summary>
    /// Para uma tentativa que acabou sem imagem e sem erro do leitor. Se nenhum dado chegou, o
    /// servidor não respondeu a tempo. Se chegaram dados, o problema é o canal.
    /// </summary>
    public static FailureKind ClassifyNoImage(bool hasNetwork, bool receivedData)
    {
        if (!hasNetwork) return FailureKind.NoNetwork;
        return receivedData ? FailureKind.Unavailable : FailureKind.ServerUnreachable;
    }
}

public sealed record DisplayModeInfo(int Id, int Width, int Height, float RefreshRate);

public static class DisplayModeMatcher
{
    private const float MinSmoothRefresh = 45f;
    private static readonly float[] CommonFrameRates = [23.976f, 25f, 29.97f, 50f, 59.94f];

    /// <summary>Aproxima a taxa medida à mais próxima das habituais. <c>null</c> se não for de confiança.</summary>
    public static float? SnapFrameRate(float measured)
    {
        var best = CommonFrameRates[0];
        foreach (var rate in CommonFrameRates)
        {
            if (MathF.Abs(rate - measured) < MathF.Abs(best - measured)) best = rate;
        }
        return MathF.Abs(best - measured) / best <= 0.06f ? best : null;
    }

    /// <summary>
    /// Modo com a mesma resolução cuja frequência é múltipla da taxa do vídeo, ou <c>null</c> se o
    /// atual já servir ou nenhum servir. Evita frequências baixas, como 25 Hz, que tornam o menu pesado.
    /// </summary>
    public static DisplayModeInfo? BestMode(IReadOnlyList<DisplayModeInfo> modes, DisplayModeInfo current, float frameRate)
    {
        if (Matches(current.RefreshRate, frameRate)) return null;
        DisplayModeInfo? best = null;
        foreach (var mode in modes)
        {
            if (mode.Width != current.Width || mode.Height != current.Height) continue;
            if (!Matches(mode.RefreshRate, frameRate)) continue;
            if (best == null || mode.RefreshRate < best.RefreshRate) best = mode;
        }
        return best;
    }

    private static bool Matches(float refreshRate, float frameRate)
    {
        if (refreshRate < MinSmoothRefresh) return false;
        var ratio = refreshRate / frameRate;
        var multiple = (int)MathF.Round(ratio, MidpointRounding.AwayFromZero);
        return multiple >= 1 && MathF.Abs(ratio - multiple) / multiple <= 0.002f;
    }
}

/// <summary>
/// Num canal em direto o servidor envia ao ritmo do vídeo, por isso o buffer não volta a crescer
/// sozinho depois de uma quebra. Abrandar um pouco a reprodução recupera-o antes de a imagem parar.
/// </summary>
public static class BufferRecovery
{
    public const float SlowSpeed = 0.96f;

    /// <summary>Abranda abaixo de metade do buffer máximo e volta ao normal a três quartos.</summary>
    public static bool ShouldSlow(long bufferedMs, bool slowing, int maxBufferMs) =>
        slowing ? bufferedMs < maxBufferMs * 3 / 4 : bufferedMs < maxBufferMs / 2;
}

/// <summary>
/// Taxa de imagens do canal, contada com as imagens descartadas e corrigida pela velocidade.
/// Só é de confiança quando duas medições seguidas dão o mesmo valor.
/// </summary>
public sealed class FrameRateDetector
{
    private float? previous;

    public float? Add(int frames, float seconds, float speed)
    {
        if (seconds <= 0f || speed <= 0f) return null;
        var snapped = DisplayModeMatcher.SnapFrameRate(frames / seconds / speed);
        var confirmed = snapped != null && snapped == previous ? snapped : null;
        previous = snapped;
        return confirmed;
    }
}
