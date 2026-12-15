namespace Offside.Core.Library;

/// <summary>Regras da ordem das categorias escolhida pelo utilizador.</summary>
public static class CategoryOrder
{
    /// <summary>
    /// A ordem completa depois de o utilizador reordenar só algumas categorias, por exemplo as
    /// visíveis no ecrã principal. Essas ocupam os lugares que já tinham entre si, pela ordem nova,
    /// e as outras, como as escondidas, ficam onde estavam.
    /// </summary>
    public static IReadOnlyList<string> Merge(IReadOnlyList<string> current, IReadOnlyList<string> reordered)
    {
        var currentSet = current.ToHashSet(StringComparer.Ordinal);
        var moved = reordered.Where(currentSet.Contains).Distinct(StringComparer.Ordinal).ToList();
        var movedSet = moved.ToHashSet(StringComparer.Ordinal);
        var next = 0;
        return current.Select(id => movedSet.Contains(id) ? moved[next++] : id).ToList();
    }
}
