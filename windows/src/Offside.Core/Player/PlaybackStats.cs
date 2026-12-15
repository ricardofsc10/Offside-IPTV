using System.Globalization;
using Offside.Core.Xtream;

namespace Offside.Core.Player;

/// <summary>As medições do canal aberto, para as estatísticas no ecrã e o resumo da sessão.</summary>
public sealed record PlaybackStats(
    StreamFormat? Format = null,
    int? Width = null,
    int? Height = null,
    float? Fps = null,
    string? Codec = null,
    long? FirstFrameMs = null,
    long BufferedMs = 0,
    int Rebuffers = 0,
    int Reconnects = 0,
    int DroppedFrames = 0,
    int Slowdowns = 0)
{
    /// <summary>Só tem números, para poder ir para o registo sem expor a conta nem o canal.</summary>
    public string LogLine() =>
        $"format={Format?.Code() ?? "null"} firstFrameMs={Show(FirstFrameMs)} video={Show(Width)}x{Show(Height)} " +
        $"fps={Show(Fps)} codec={Codec ?? "null"} bufferedMs={Show(BufferedMs)} rebuffers={Show(Rebuffers)} " +
        $"reconnects={Show(Reconnects)} dropped={Show(DroppedFrames)} slowdowns={Show(Slowdowns)}";

    private static string Show(object? value) =>
        value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value?.ToString() ?? "null";
}
