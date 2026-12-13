using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Offside.Core.Library;

public static class SyncPolicy
{
    public const long IntervalMs = 8L * 60 * 60 * 1000;

    /// <summary>Também sincroniza se o relógio tiver andado para trás, para não ficar preso a uma data futura.</summary>
    public static bool IsDue(long? lastSyncAt, long now) =>
        lastSyncAt is not { } last || now < last || now - last >= IntervalMs;
}

public static partial class TextNormalizer
{
    [GeneratedRegex(@"\p{M}+")]
    private static partial Regex Marks();

    /// <summary>Sem acentos nem maiúsculas, para a pesquisa encontrar "Benfica" ao escrever "benfica".</summary>
    public static string Normalize(string text) =>
        Marks().Replace(SafeNormalize(text, NormalizationForm.FormD), "")
            .ToLowerInvariant()
            .Trim();

    /// <summary>Padrão LIKE para pesquisar em qualquer parte do nome, com <c>%</c> e <c>_</c> tratados como texto.</summary>
    public static string LikePattern(string query)
    {
        var escaped = Normalize(query)
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");
        return "%" + escaped + "%";
    }

    /// <summary>Um texto com caracteres inválidos fica como está, como no Java, em vez de lançar uma exceção.</summary>
    internal static string SafeNormalize(string text, NormalizationForm form)
    {
        try
        {
            return text.Normalize(form);
        }
        catch (ArgumentException)
        {
            return text;
        }
    }
}

public static class ProgressPolicy
{
    /// <summary>A partir daqui conta como visto, porque os créditos finais raramente se veem até ao fim.</summary>
    public const double FinishedFraction = 0.95;

    /// <summary>Abaixo disto não vale a pena retomar: é quase o mesmo que começar do início.</summary>
    public const long MinResumeMs = 10_000L;

    public static bool IsFinished(long positionMs, long durationMs) =>
        durationMs > 0 && positionMs >= durationMs * FinishedFraction;

    /// <summary>Onde retomar, ou <c>null</c> para começar do início.</summary>
    public static long? ResumePositionMs(long? positionMs, long? durationMs, bool? finished)
    {
        if (positionMs is not { } position || finished == true || position < MinResumeMs) return null;
        if (durationMs is { } duration && IsFinished(position, duration)) return null;
        return position;
    }
}

public static class ProgressFraction
{
    /// <summary>Fração vista para a barra de progresso, ou <c>null</c> sem dados suficientes.</summary>
    public static float? Of(long? positionMs, long? durationMs)
    {
        if (positionMs is not { } position || durationMs is not { } duration || duration <= 0) return null;
        return Math.Clamp((float)position / duration, 0f, 1f);
    }
}

public static class EpisodesPolicy
{
    /// <summary>Os episódios guardados voltam a ser pedidos ao abrir a série, se tiverem mais do que isto.</summary>
    public const long RefreshMs = SyncPolicy.IntervalMs;

    public static bool IsStale(long? fetchedAt, long now) =>
        fetchedAt is not { } fetched || now < fetched || now - fetched >= RefreshMs;
}

/// <summary>Conta as extensões dos ficheiros, só para medir. Não guarda títulos.</summary>
public sealed class ExtensionCounter
{
    private readonly SortedDictionary<string, int> counts = new(StringComparer.Ordinal);

    public void Add(string extension) =>
        counts[extension] = counts.TryGetValue(extension, out var count) ? count + 1 : 1;

    /// <summary>Por exemplo <c>mkv:120,mp4:3400</c>.</summary>
    public override string ToString() =>
        string.Join(",", counts.Select(it => it.Key + ":" + it.Value.ToString(CultureInfo.InvariantCulture)));
}

/// <summary>
/// Os IDs vistos numa sincronização, guardados num long[] em vez de um conjunto, para 200 000
/// títulos ocuparem pouca memória.
/// </summary>
public sealed class IdCollector
{
    private long[] ids = new long[1024];
    private int size;

    public void Add(long id)
    {
        if (size == ids.Length) Array.Resize(ref ids, size * 2);
        ids[size++] = id;
    }

    /// <summary>Os IDs de <paramref name="existing"/> que não foram vistos: os que desapareceram do fornecedor.</summary>
    public IReadOnlyList<long> MissingFrom(IReadOnlyList<long> existing)
    {
        var seen = ids.AsSpan(0, size).ToArray();
        Array.Sort(seen);
        var missing = new List<long>();
        foreach (var id in existing)
        {
            if (Array.BinarySearch(seen, id) < 0) missing.Add(id);
        }
        return missing;
    }
}
