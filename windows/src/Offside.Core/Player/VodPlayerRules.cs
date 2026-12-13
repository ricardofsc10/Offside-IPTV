namespace Offside.Core.Player;

/// <summary>Avançar e recuar com as setas. Com a tecla premida, os saltos aumentam.</summary>
public static class SeekSteps
{
    private const long ShortMs = 10_000L;
    private const long MediumMs = 30_000L;
    private const long LongMs = 60_000L;
    private const int MediumAfter = 5;
    private const int LongAfter = 15;

    /// <summary><paramref name="repeatCount"/>: 0 no primeiro toque e a subir enquanto a tecla está premida.</summary>
    public static long StepMs(int repeatCount) =>
        repeatCount >= LongAfter ? LongMs : repeatCount >= MediumAfter ? MediumMs : ShortMs;

    /// <summary>Posição de destino, sem passar do início nem do fim.</summary>
    public static long Target(long fromMs, long deltaMs, long? durationMs)
    {
        var end = durationMs is { } d && d > 0 ? d : long.MaxValue;
        return Math.Clamp(fromMs + deltaMs, 0L, end);
    }
}

public enum VodFailureKind { NoNetwork, ServerUnreachable, Refused, Unavailable, UnsupportedFormat }

public static class VodFailurePolicy
{
    /// <summary>
    /// Um formato que o leitor não sabe ler falha sempre da mesma maneira, por isso não vale a pena
    /// tentar de novo. Um ficheiro "mal formado" fica de fora, porque muitas vezes é uma página de erro
    /// do servidor, e um erro a meio da descodificação pode ser passageiro.
    /// </summary>
    public static VodFailureKind Classify(PlaybackError error, bool hasNetwork)
    {
        if (error.FormatUnsupported) return VodFailureKind.UnsupportedFormat;
        return FailureClassifier.Classify(error, hasNetwork) switch
        {
            FailureKind.NoNetwork => VodFailureKind.NoNetwork,
            FailureKind.ServerUnreachable => VodFailureKind.ServerUnreachable,
            FailureKind.Refused => VodFailureKind.Refused,
            _ => VodFailureKind.Unavailable,
        };
    }

    public static bool ShouldRetry(VodFailureKind kind) => kind != VodFailureKind.UnsupportedFormat;
}

/// <summary>Línguas que interessam nas legendas. As outras ficam escondidas em "Outras línguas".</summary>
public enum TrackLanguage { English, Portuguese, Brazilian, Other }

/// <summary>
/// Uma faixa de áudio ou de legendas. <paramref name="TrackId"/> é o id da faixa no mpv; nas
/// legendas, <c>null</c> quer dizer "Desligadas".
/// </summary>
public sealed record TrackOption(
    string Label,
    long? TrackId,
    bool Selected,
    TrackLanguage Language = TrackLanguage.Other,
    bool Forced = false);

public static class TrackLanguages
{
    private static readonly string[] BrazilMarkers = ["brazil", "brasil", "pt-br", "(br)", "[br]"];

    /// <summary>
    /// A língua de uma faixa, pelo código do ficheiro e pelo nome dela. Muitos ficheiros marcam
    /// as duas legendas portuguesas só com "por", e só o nome diz qual é a do Brasil.
    /// </summary>
    public static TrackLanguage Of(string? language, string? label)
    {
        var code = (language ?? "").ToLowerInvariant().Replace('_', '-');
        var name = (label ?? "").ToLowerInvariant();
        var portuguese = code == "pt" || code.StartsWith("pt-", StringComparison.Ordinal) || code == "por" ||
            name.Contains("portug", StringComparison.Ordinal) || name.Contains("european", StringComparison.Ordinal);
        if (portuguese && (code == "pt-br" || BrazilMarkers.Any(m => name.Contains(m, StringComparison.Ordinal))))
        {
            return TrackLanguage.Brazilian;
        }
        if (portuguese) return TrackLanguage.Portuguese;
        if (code == "en" || code.StartsWith("en-", StringComparison.Ordinal) || code == "eng" ||
            name.Contains("english", StringComparison.Ordinal))
        {
            return TrackLanguage.English;
        }
        return TrackLanguage.Other;
    }

    /// <summary>O nome a mostrar. As portuguesas têm sempre o mesmo nome, seja qual for o do ficheiro.</summary>
    public static string DisplayName(
        TrackLanguage language,
        string fileName,
        string portuguese = "Português",
        string brazilian = "Português (Brasil)") => language switch
        {
            TrackLanguage.Portuguese => portuguese,
            TrackLanguage.Brazilian => brazilian,
            _ => fileName,
        };

    /// <summary>
    /// As legendas a ligar ao abrir: as portuguesas completas, e só sem essas as do Brasil.
    /// <c>null</c> deixa a escolha do mpv, que já liga as forçadas.
    /// </summary>
    public static TrackOption? PreferredSubtitle(IEnumerable<TrackOption> options)
    {
        var list = options as IReadOnlyList<TrackOption> ?? options.ToList();
        return list.FirstOrDefault(o => o.Language == TrackLanguage.Portuguese && !o.Forced)
            ?? list.FirstOrDefault(o => o.Language == TrackLanguage.Brazilian && !o.Forced);
    }
}
