using Offside.Core.Library;

namespace Offside.Core.Tests.Library;

public class VodRulesTests
{
    [Fact]
    public void ContaComoVistoAPartirDe95PorCento()
    {
        Assert.False(ProgressPolicy.IsFinished(positionMs: 94_000, durationMs: 100_000));
        Assert.True(ProgressPolicy.IsFinished(positionMs: 95_000, durationMs: 100_000));
        Assert.False(ProgressPolicy.IsFinished(positionMs: 95_000, durationMs: 0));
    }

    [Fact]
    public void RetomaSoQuandoValeAPena()
    {
        Assert.Equal(600_000L, ProgressPolicy.ResumePositionMs(600_000, 6_000_000, finished: false));
        Assert.Null(ProgressPolicy.ResumePositionMs(null, null, null));
        Assert.Null(ProgressPolicy.ResumePositionMs(5_000, 6_000_000, finished: false));
        Assert.Null(ProgressPolicy.ResumePositionMs(600_000, 6_000_000, finished: true));
        Assert.Null(ProgressPolicy.ResumePositionMs(5_800_000, 6_000_000, finished: false));
        // Sem duração conhecida, retoma na posição guardada.
        Assert.Equal(600_000L, ProgressPolicy.ResumePositionMs(600_000, null, finished: null));
    }

    [Fact]
    public void FracaoVistaFicaEntreZeroEUm()
    {
        Assert.Equal(0.25f, ProgressFraction.Of(250, 1_000));
        Assert.Equal(1f, ProgressFraction.Of(2_000, 1_000));
        Assert.Null(ProgressFraction.Of(250, 0));
        Assert.Null(ProgressFraction.Of(null, 1_000));
    }

    [Fact]
    public void EpisodiosGuardadosFicamAntigosAoFimDe8Horas()
    {
        const long hour = 60 * 60 * 1000L;
        Assert.True(EpisodesPolicy.IsStale(null, 10 * hour));
        Assert.False(EpisodesPolicy.IsStale(10 * hour, 17 * hour));
        Assert.True(EpisodesPolicy.IsStale(10 * hour, 18 * hour));
        Assert.True(EpisodesPolicy.IsStale(10 * hour, 9 * hour));
    }

    [Fact]
    public void ContaExtensoesPorOrdemAlfabetica()
    {
        var counter = new ExtensionCounter();
        foreach (var extension in new[] { "mp4", "mkv", "mp4" }) counter.Add(extension);
        Assert.Equal("mkv:1,mp4:2", counter.ToString());
    }

    [Fact]
    public void IdsQueDesapareceramDoFornecedor()
    {
        var seen = new IdCollector();
        for (var id = 1L; id <= 3000L; id++)
        {
            if (id % 3L != 0L) seen.Add(id);
        }
        var missing = seen.MissingFrom([1, 3, 6, 2999, 3000, 5000]);
        Assert.Equal([3L, 6L, 3000L, 5000L], missing);
    }
}
