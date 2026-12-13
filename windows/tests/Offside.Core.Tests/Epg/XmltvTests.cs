using System.Text;
using Offside.Core.Epg;

namespace Offside.Core.Tests.Epg;

public class XmltvTests
{
    internal const string Sample = """
        <?xml version="1.0" encoding="UTF-8"?>
        <tv>
          <channel id="SportTV1.pt">
            <display-name>PT - Sport TV 1</display-name>
            <icon src="https://example.test/a.png" />
            <display-name lang="pt">VO: SPORT TV 1 ᴴᴰ</display-name>
          </channel>
          <channel id="Kids.pt"><display-name>Kids</display-name></channel>
          <channel><display-name>Sem id</display-name></channel>
          <programme start="20261109200000 +0000" stop="20261109220000 +0000" channel="SportTV1.pt">
            <category lang="pt">Desporto</category>
            <credits><actor>Alguém</actor></credits>
            <title lang="en">Benfica vs Porto</title>
            <title lang="pt">Benfica - Porto</title>
            <desc lang="pt">Liga Portugal.</desc>
          </programme>
          <programme start="20261109100000 +0100" stop="20261109110000 +0100" channel="Kids.pt">
            <title>Desenhos</title>
            <category>Infantil</category>
          </programme>
          <programme start="20261101000000 +0000" stop="20261101010000 +0000" channel="Kids.pt">
            <title>Antigo</title>
          </programme>
          <programme start="mau" stop="20261109110000 +0000" channel="Kids.pt"><title>X</title></programme>
          <programme start="20261109120000 +0000" stop="20261109130000 +0000" channel="Kids.pt"><desc>Sem título</desc></programme>
        </tv>
        """;

    private static (List<XmltvChannel> Channels, List<XmltvProgram> Programs) Parse(Func<long, long, bool>? keep = null)
    {
        if (keep == null) keep = (_, _) => true;
        var channels = new List<XmltvChannel>();
        var programs = new List<XmltvProgram>();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(Sample));
        XmltvParser.Parse(input, keep, channels.Add, programs.Add);
        return (channels, programs);
    }

    [Fact]
    public void LeCanaisComTodosOsNomesEIgnoraOsQueNaoTemId()
    {
        var (channels, _) = Parse();
        Assert.Equal(["SportTV1.pt", "Kids.pt"], channels.Select(it => it.Id));
        Assert.Equal(["PT - Sport TV 1", "VO: SPORT TV 1 ᴴᴰ"], channels[0].Names);
    }

    [Fact]
    public void LeProgramasPrefereOTituloEmPortuguesEMarcaODesporto()
    {
        var (_, programs) = Parse();
        var game = programs[0];
        Assert.Equal("Benfica - Porto", game.Title);
        Assert.Equal("Liga Portugal.", game.Description);
        Assert.True(game.Sport);
        Assert.False(programs[1].Sport);
        // Sem título ou com data inválida, o programa fica de fora.
        Assert.Equal(["Benfica - Porto", "Desenhos", "Antigo"], programs.Select(it => it.Title));
    }

    [Fact]
    public void SoGuardaOsProgramasDaJanelaPedida()
    {
        var from = XmltvParser.ParseTime("20261109000000 +0000")!.Value;
        var (_, programs) = Parse((_, stop) => stop > from);
        Assert.Equal(["Benfica - Porto", "Desenhos"], programs.Select(it => it.Title));
    }

    [Fact]
    public void LeHorasComFusoESemFuso()
    {
        Assert.Equal(1_794_254_400_000L, XmltvParser.ParseTime("20261109200000 +0000"));
        Assert.Equal(1_794_250_800_000L, XmltvParser.ParseTime("20261109200000 +0100"));
        Assert.Equal(1_794_254_400_000L, XmltvParser.ParseTime("202611092000"));
        Assert.Equal(1_794_256_200_000L, XmltvParser.ParseTime("20261109200000 -00:30"));
        Assert.Null(XmltvParser.ParseTime("2026-11-09"));
        Assert.Null(XmltvParser.ParseTime("20261332200000 +0000"));
        Assert.Null(XmltvParser.ParseTime(null));
    }

    [Fact]
    public void XmlPartidoDaMalformed()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("<tv><channel id=\"a\"><display-name>A</display-name>"));
        var e = Assert.Throws<EpgException>(() => XmltvParser.Parse(input, (_, _) => true, _ => { }, _ => { }));
        Assert.Equal("malformed", e.Reason);
    }

    [Fact]
    public void LigaPeloIdPeloIdComOutrasMaiusculasEPeloNome()
    {
        XmltvChannel[] guide =
        [
            new("SportTV1.pt", ["VO: SPORT TV 1 ᴴᴰ"]),
            new("Kids.pt", ["Kids"]),
        ];
        var (links, report) = EpgMatcher.Link(
            [
                new ChannelEpgKey(1, "SportTV1.pt", "qualquer"),
                new ChannelEpgKey(2, "kids.PT", "outro"),
                new ChannelEpgKey(3, null, "VO: Sport TV 1 HD"),
                new ChannelEpgKey(4, "", "Sem guia"),
            ],
            guide);
        Assert.Equal(3, links.Count);
        Assert.Equal("SportTV1.pt", links[1]);
        Assert.Equal("Kids.pt", links[2]);
        Assert.Equal("SportTV1.pt", links[3]);
        Assert.Equal(new EpgLinkReport(ById: 2, ByName: 1, Unlinked: 1), report);
    }

    [Fact]
    public void GuiaDaOProgramaAtualOsSeguintesEODesportoADar()
    {
        var sport = new EpgProgram("S", 1_000, 2_000, "Jogo", Sport: true);
        var after = new EpgProgram("S", 2_000, 3_000, "Resumo", Sport: false);
        var kids = new EpgProgram("K", 1_000, 2_000, "Desenhos", Sport: false);
        var guide = new EpgGuide(
            new Dictionary<long, string> { [1] = "S", [2] = "S", [3] = "K" },
            new Dictionary<string, IReadOnlyList<EpgProgram>> { ["S"] = [sport, after], ["K"] = [kids] });
        Assert.Equal(sport, guide.Now(2, 1_500));
        Assert.Equal(after, guide.Now(1, 2_000));
        Assert.Null(guide.Now(9, 1_500));
        Assert.Equal([sport, after], guide.Upcoming(1, 1_500, 5));
        Assert.Equal([after], guide.Upcoming(1, 2_500, 5));
        var live = Assert.Single(guide.SportNow(1_500));
        Assert.Equal("S", live.Key);
        Assert.Equal(sport, live.Value);
        Assert.Equal(0.5f, sport.Progress(1_500));
        Assert.False(guide.IsEmpty);
        Assert.True(EpgGuide.Empty.IsEmpty);
    }
}
