using Offside.Core.Library;

namespace Offside.Core.Tests.Library;

public class LibraryRulesTests
{
    private const long Now = 100L * SyncPolicy.IntervalMs;

    [Fact]
    public void SincronizaSeNuncaSincronizou() => Assert.True(SyncPolicy.IsDue(null, Now));

    [Fact]
    public void NaoSincronizaAntesDas8Horas() => Assert.False(SyncPolicy.IsDue(Now - SyncPolicy.IntervalMs + 1, Now));

    [Fact]
    public void SincronizaAs8Horas() => Assert.True(SyncPolicy.IsDue(Now - SyncPolicy.IntervalMs, Now));

    [Fact]
    public void SincronizaSeORelogioAndouParaTras() => Assert.True(SyncPolicy.IsDue(Now + 1, Now));

    [Fact]
    public void NormalizaAcentosEMaiusculas()
    {
        Assert.Equal("sao joao fc", TextNormalizer.Normalize("  São João FC "));
        Assert.Equal("acores", TextNormalizer.Normalize("AÇORES"));
    }

    [Fact]
    public void PadraoDePesquisaNormalizaEProcuraEmQualquerParte() =>
        Assert.Equal("%sao joao%", TextNormalizer.LikePattern(" São João "));

    [Fact]
    public void PadraoDePesquisaTrataCaracteresEspeciaisComoTexto()
    {
        Assert.Equal("%100\\%%", TextNormalizer.LikePattern("100%"));
        Assert.Equal("%a\\_b%", TextNormalizer.LikePattern("a_b"));
        Assert.Equal("%a\\\\b%", TextNormalizer.LikePattern("a\\b"));
    }
}
