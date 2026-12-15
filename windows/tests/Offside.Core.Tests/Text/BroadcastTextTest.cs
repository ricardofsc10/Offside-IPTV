using Offside.Core.Text;

namespace Offside.Core.Tests.Text;

public class BroadcastTextTest
{
    [Fact]
    public void ShortNameDropsTheCountryAndTheQuality()
    {
        Assert.Equal("ARENA 1", BroadcastText.ChannelTag("PT: Arena 1 FHD"));
        Assert.Equal("SPORT TV 1", BroadcastText.ChannelTag("PT | Sport TV 1 HD"));
        Assert.Equal("CANAL SETE", BroadcastText.ChannelTag("Canal Sete 4K"));
        Assert.Equal("TRIBUNA SUR 1", BroadcastText.ChannelTag("ES: Tribuna Sur 1 ᴴᴰ"));
    }

    [Fact]
    public void NameWithOnlyTheQualityStaysAsItIs()
    {
        Assert.Equal("HD", BroadcastText.ChannelTag("HD"));
    }

    [Fact]
    public void SplitsTheCompetitionFromTheMatch()
    {
        var match = ProgramTitles.MatchTitle("Liga: Leões do Mar - Atlético Norte");
        Assert.Equal("Liga", match.Competition);
        Assert.Equal("Leões do Mar – Atlético Norte", match.Title);
    }

    [Fact]
    public void OnlySportHasACompetition()
    {
        var novela = ProgramTitles.ProgramTitle("Novela: Laços de Família", sport: false);
        Assert.Null(novela.Competition);
        Assert.Equal("Novela: Laços de Família", novela.Title);
        var jogo = ProgramTitles.ProgramTitle("Taça: Ribeira FC - Os Unidos", sport: true);
        Assert.Equal("Taça", jogo.Competition);
        Assert.Equal("Ribeira FC – Os Unidos", jogo.Title);
    }

    [Fact]
    public void ALongPrefixIsNotACompetition()
    {
        var match = ProgramTitles.MatchTitle("Uma frase muito comprida antes dos dois pontos: resto");
        Assert.Null(match.Competition);
    }
}
