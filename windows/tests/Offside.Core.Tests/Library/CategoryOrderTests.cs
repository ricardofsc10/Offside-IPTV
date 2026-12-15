using Offside.Core.Library;

namespace Offside.Core.Tests.Library;

public class CategoryOrderTests
{
    [Fact]
    public void OrdemCompletaSubstituiTudo() =>
        Assert.Equal(["c", "a", "b"], CategoryOrder.Merge(["a", "b", "c"], ["c", "a", "b"]));

    [Fact]
    public void EscondidasFicamNoSeuLugar() =>
        // "h" está escondida, por isso o ecrã principal só mostra a, b e c.
        Assert.Equal(["c", "h", "a", "b"], CategoryOrder.Merge(["a", "h", "b", "c"], ["c", "a", "b"]));

    [Fact]
    public void IdsQueJaNaoExistemSaoIgnorados() =>
        Assert.Equal(["b", "a"], CategoryOrder.Merge(["a", "b"], ["x", "b", "a"]));
}
