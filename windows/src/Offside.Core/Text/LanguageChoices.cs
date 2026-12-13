using System.Globalization;

namespace Offside.Core.Text;

/// <summary>
/// As regras da escolha de língua. Uma escolha é a etiqueta da língua (en, pt-PT, ar), ou nula
/// para seguir o Windows.
/// </summary>
public static class LanguageChoices
{
    /// <summary>values-pt é português de Portugal. Sem a região, as datas sairiam como no Brasil.</summary>
    private static readonly Dictionary<string, string> Regions = new(StringComparer.Ordinal) { ["pt"] = "pt-PT" };

    /// <summary>As línguas com tradução, a partir dos nomes das pastas: o inglês primeiro, as outras por ordem.</summary>
    public static IReadOnlyList<string> FromFolders(string folders) =>
        folders.Split(',')
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(WithRegion)
            .ToList();

    /// <summary>A língua com a região certa, quando a pasta não a tem.</summary>
    public static string WithRegion(string language) => Regions.TryGetValue(language, out var tag) ? tag : language;

    /// <summary>A escolha guardada. As versões até à 0.3 guardavam o nome de uma lista fixa.</summary>
    public static string? Stored(string? value, IReadOnlyList<string> available)
    {
        var choice = value switch
        {
            null or "AUTOMATIC" => null,
            "PORTUGUESE" => "pt-PT",
            "ENGLISH" => "en",
            _ => value,
        };
        return choice != null && available.Contains(choice) ? choice : null;
    }

    /// <summary>
    /// A opção ao lado, com as setas: automática, depois cada língua, e de volta ao princípio.
    /// Para trás com <paramref name="forward"/> falso.
    /// </summary>
    public static string? Step(string? current, IReadOnlyList<string> available, bool forward = true)
    {
        var options = new List<string?> { null };
        options.AddRange(available);
        var index = Math.Max(options.IndexOf(current), 0);
        var next = index + (forward ? 1 : -1);
        var size = options.Count;
        return options[((next % size) + size) % size];
    }

    /// <summary>O nome de uma língua escrito nela própria, para quem não lê a atual a encontrar.</summary>
    public static string NativeName(string tag)
    {
        var culture = CultureInfo.GetCultureInfo(tag);
        var language = culture.IsNeutralCulture || culture.Parent.Equals(CultureInfo.InvariantCulture) ? culture : culture.Parent;
        var name = language.NativeName;
        if (name.Length == 0) return tag;
        return language.TextInfo.ToUpper(name[0]) + name[1..];
    }
}
