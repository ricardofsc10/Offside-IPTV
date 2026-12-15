using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Offside.Core.Text;

/// <summary>
/// Os textos da app, os mesmos da app Android. Procura primeiro nos do Windows (que substituem os
/// que só fazem sentido na TV) e depois nos Android, na língua escolhida e depois em inglês. Sem
/// texto, devolve o próprio nome, para a falta se ver logo.
/// </summary>
public static class Strings
{
    private const string Fallback = "en";
    private static readonly Assembly Resources = typeof(Strings).Assembly;
    private static readonly Regex ResourceName = new(@"^strings\.android\.([A-Za-z]{2,3}(?:-[A-Za-z0-9]+)*)\.xml$", RegexOptions.CultureInvariant);
    private static readonly Lazy<IReadOnlyList<string>> Languages = new(DiscoverLanguages);
    private static volatile State? current;

    /// <summary>As línguas com tradução, por exemplo <c>en</c>, <c>ar</c>, <c>pt-PT</c>: o inglês primeiro.</summary>
    public static IReadOnlyList<string> Available => Languages.Value;

    /// <summary>O código da língua em uso, só a língua: <c>en</c>, <c>pt</c> ou <c>ar</c>.</summary>
    public static string Language => Current.Language;

    /// <summary>A cultura da língua em uso, para as datas e os números.</summary>
    public static CultureInfo Culture => Current.Culture;

    public static bool IsRightToLeft => Current.Culture.TextInfo.IsRightToLeft;

    private static State Current => current ?? Load(null);

    /// <summary>
    /// Escolhe a língua: uma etiqueta como <c>pt-PT</c> ou <c>ar</c>, ou <c>null</c> para seguir o
    /// Windows. Uma língua sem tradução fica em inglês.
    /// </summary>
    public static void Initialize(string? languageTag) => Load(languageTag);

    /// <summary>Um texto. Sem argumentos fica tal como está, como no Android.</summary>
    public static string Get(string name, params object?[] args)
    {
        var state = Current;
        foreach (var table in state.Chain)
        {
            if (table.Table.Strings.TryGetValue(name, out var value)) return Format(value, state.Culture, args);
        }
        return name;
    }

    /// <summary>Um texto com plural. Sem argumentos, o número entra no lugar de <c>%d</c>.</summary>
    public static string Plural(string name, int count, params object?[] args)
    {
        var state = Current;
        object?[] values = args.Length == 0 ? [count] : args;
        foreach (var table in state.Chain)
        {
            if (!table.Table.Plurals.TryGetValue(name, out var items)) continue;
            if (items.TryGetValue(PluralRules.Category(table.Language, count), out var value) ||
                items.TryGetValue("other", out value))
            {
                return FormatAlways(value, state.Culture, values);
            }
        }
        return name;
    }

    /// <summary>Se existe um texto ou um plural com este nome.</summary>
    public static bool Contains(string name) =>
        Current.Chain.Any(t => t.Table.Strings.ContainsKey(name) || t.Table.Plurals.ContainsKey(name));

    private static string Format(TextValue value, CultureInfo culture, object?[] args) =>
        args.Length == 0 ? value.Raw : FormatAlways(value, culture, args);

    private static string FormatAlways(TextValue value, CultureInfo culture, object?[] args)
    {
        try
        {
            return string.Format(culture, value.Format, args);
        }
        catch (FormatException)
        {
            // Uma tradução com mais argumentos do que os dados não pode fechar a app.
            return value.Raw;
        }
    }

    private static State Load(string? languageTag)
    {
        var tag = string.IsNullOrWhiteSpace(languageTag) ? CultureInfo.CurrentUICulture.Name : languageTag.Trim();
        var language = PrimaryLanguage(tag);
        if (Resources.GetManifestResourceInfo($"strings.android.{language}.xml") == null) language = Fallback;
        var chain = new List<LoadedTable>();
        AddTable(chain, "windows", language);
        AddTable(chain, "android", language);
        if (language != Fallback)
        {
            AddTable(chain, "windows", Fallback);
            AddTable(chain, "android", Fallback);
        }
        var state = new State(language, CultureFor(tag, language), chain);
        current = state;
        return state;
    }

    private static void AddTable(List<LoadedTable> chain, string source, string language)
    {
        using var stream = Resources.GetManifestResourceStream($"strings.{source}.{language}.xml");
        if (stream == null) return;
        try
        {
            chain.Add(new LoadedTable(language, TextTable.Parse(stream)));
        }
        catch (System.Xml.XmlException)
        {
            // Um ficheiro estragado não pode deixar a app sem textos: ficam os seguintes.
        }
    }

    /// <summary>
    /// A cultura das datas. values-pt é português de Portugal; uma etiqueta com região, como a do
    /// Windows, fica com essa região se for da mesma língua.
    /// </summary>
    private static CultureInfo CultureFor(string tag, string language)
    {
        try
        {
            if (tag.Contains('-') && PrimaryLanguage(tag) == language) return CultureInfo.GetCultureInfo(tag);
            return CultureInfo.GetCultureInfo(LanguageChoices.WithRegion(language));
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static string PrimaryLanguage(string tag)
    {
        var dash = tag.IndexOfAny(['-', '_']);
        return (dash < 0 ? tag : tag[..dash]).ToLowerInvariant();
    }

    private static IReadOnlyList<string> DiscoverLanguages()
    {
        var found = Resources.GetManifestResourceNames()
            .Select(n => ResourceName.Match(n))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var ordered = found.Where(l => l == Fallback)
            .Concat(found.Where(l => l != Fallback).OrderBy(l => l, StringComparer.Ordinal));
        return LanguageChoices.FromFolders(string.Join(",", ordered));
    }

    private sealed record LoadedTable(string Language, TextTable Table);

    private sealed record State(string Language, CultureInfo Culture, IReadOnlyList<LoadedTable> Chain);
}
