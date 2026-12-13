using System.Globalization;
using Offside.Core.Text;

namespace Offside.App.Player;

/// <summary>O nome de uma língua, a partir do código das faixas, na língua da app.</summary>
public static class LanguageNames
{
    // Os ficheiros usam muitas vezes os códigos de três letras (ISO 639-2).
    private static readonly Dictionary<string, string> ThreeLetter = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["por"] = "pt", ["spa"] = "es", ["fre"] = "fr", ["fra"] = "fr", ["ger"] = "de",
        ["deu"] = "de", ["ita"] = "it", ["dut"] = "nl", ["nld"] = "nl", ["rus"] = "ru", ["ara"] = "ar",
        ["tur"] = "tr", ["pol"] = "pl", ["jpn"] = "ja", ["chi"] = "zh", ["zho"] = "zh", ["kor"] = "ko",
        ["hin"] = "hi", ["swe"] = "sv", ["nor"] = "nb", ["nob"] = "nb", ["dan"] = "da", ["fin"] = "fi",
        ["gre"] = "el", ["ell"] = "el", ["heb"] = "he", ["hun"] = "hu", ["cze"] = "cs", ["ces"] = "cs",
        ["rum"] = "ro", ["ron"] = "ro", ["ukr"] = "uk", ["bul"] = "bg", ["hrv"] = "hr", ["srp"] = "sr",
        ["slv"] = "sl", ["tha"] = "th", ["vie"] = "vi", ["ind"] = "id", ["may"] = "ms", ["msa"] = "ms",
        ["per"] = "fa", ["fas"] = "fa", ["cat"] = "ca", ["glg"] = "gl", ["baq"] = "eu", ["eus"] = "eu",
        ["alb"] = "sq", ["sqi"] = "sq", ["slo"] = "sk", ["slk"] = "sk", ["ice"] = "is", ["isl"] = "is",
    };

    public static string? Of(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code is "und" or "unk" or "mis" or "zxx") return null;
        var tag = ThreeLetter.TryGetValue(code, out var two) ? two : code;
        try
        {
            var culture = CultureInfo.GetCultureInfo(tag);
            if (culture.ThreeLetterISOLanguageName == "ivl") return code;
            // O nome na língua da própria app, como "Inglês" numa app em português.
            // Com o ICU do Windows, DisplayName vem na língua da interface (CurrentUICulture).
            var name = culture.DisplayName;
            return string.IsNullOrWhiteSpace(name) ? code : Capitalize(name);
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }

    private static string Capitalize(string name) =>
        name.Length == 0 ? name : char.ToUpper(name[0], Strings.Culture) + name[1..];
}
