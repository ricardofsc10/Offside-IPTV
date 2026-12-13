using System.Text.RegularExpressions;

namespace Offside.Core.Text;

/// <summary>Competição e jogo, quando o título vem como "Liga: Equipa A - Equipa B".</summary>
public sealed record MatchTitle(string? Competition, string Title);

public static class ProgramTitles
{
    /// <summary>Só os programas de desporto têm a competição à frente. Os outros ficam como vêm do guia.</summary>
    public static MatchTitle ProgramTitle(string title, bool sport) =>
        sport ? MatchTitle(title) : new MatchTitle(null, title);

    public static MatchTitle MatchTitle(string title)
    {
        var split = title.IndexOf(": ", StringComparison.Ordinal);
        if (split is >= 1 and <= 28)
        {
            return new MatchTitle(title[..split].Trim(), title[(split + 2)..].Trim().Replace(" - ", " – "));
        }
        return new MatchTitle(null, title.Replace(" - ", " – "));
    }
}

public static class BroadcastText
{
    // [ \t\n\x0B\f\r] e não \s: como no Java, só os espaços ASCII.
    private static readonly Regex CountryPrefix = new(@"^[ \t\n\x0B\f\r]*[A-Za-z]{2,4}[ \t\n\x0B\f\r]*[:|\-][ \t\n\x0B\f\r]*", RegexOptions.CultureInvariant);
    private static readonly Regex Whitespace = new(@"[ \t\n\x0B\f\r]+", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> QualityTokens = new(StringComparer.Ordinal)
    {
        "HD", "FHD", "UHD", "SD", "4K", "HEVC", "H265", "RAW", "50FPS", "60FPS",
    };
    private const string SuperscriptQuality = "ᴴᴰᶠᴿᴬᵂᵁˢ⁴ᴷ";

    /// <summary>Nome curto do canal para os blocos: sem o país à frente e sem a qualidade no fim.</summary>
    public static string ChannelTag(string name)
    {
        var withoutCountry = CountryPrefix.Replace(name, "");
        var words = Whitespace.Split(withoutCountry).Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
        var kept = words.Where(word =>
        {
            var clean = word.Trim('(', ')', '[', ']', '|').ToUpperInvariant();
            return !(QualityTokens.Contains(clean) || clean.All(c => SuperscriptQuality.Contains(c)));
        }).ToList();
        var text = string.Join(" ", kept.Count > 0 ? kept : words).ToUpperInvariant();
        return text.Length > 18 ? text[..18] : text;
    }
}
