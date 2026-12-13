using System.IO.Compression;
using System.Net;
using System.Text;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Tests.Library;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Epg;

public sealed class EpgRepositoryTests : IDisposable
{
    // Tem uma palavra-passe, para confirmar que nunca aparece nos erros.
    private const string Url = "http://example.test/xmltv.php?username=test&password=example";

    private readonly TestDatabase test = new();
    private readonly FakeXtreamSource source = new();
    private Func<HttpRequestMessage, HttpResponseMessage> respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
    private readonly HttpClient http;
    private readonly EpgRepository repository;
    private long now = XmltvParser.ParseTime("20261109210000 +0000")!.Value;

    public EpgRepositoryTests()
    {
        http = new HttpClient(new FakeHandler(request => respond(request)));
        repository = new EpgRepository(test.Database, http, () => now);
    }

    public void Dispose()
    {
        http.Dispose();
        test.Dispose();
    }

    [Fact]
    public async Task ImportaGuiaComprimidoELigaOsCanais()
    {
        await SyncChannels();
        respond = _ => Ok(Gzip(Encoding.UTF8.GetBytes(XmltvTests.Sample)));

        var report = await repository.RefreshAsync(Url);

        Assert.Equal(2, report.Channels);
        // Só o jogo fica dentro da janela: os outros acabaram mais de 3 horas antes.
        Assert.Equal(1, report.Programs);
        Assert.Equal(new EpgLinkReport(ById: 1, ByName: 1, Unlinked: 1), report.Link);
        Assert.DoesNotContain("example", report.LogLine());
        var info = await repository.InfoAsync();
        Assert.Equal(2, info?.Linked);
        Assert.DoesNotContain("example", info?.SourceKey);
        Assert.False(await repository.IsRefreshDueAsync(Url));
        Assert.True(await repository.IsRefreshDueAsync(Url + "&other=1"));

        var guide = await repository.LoadGuideAsync();
        Assert.Equal("Benfica - Porto", guide.Now(1, now)?.Title);
        Assert.Equal("Benfica - Porto", guide.Now(2, now)?.Title);
        Assert.Null(guide.Now(3, now));

        // Os canais 1 e 2 ligam-se ao mesmo canal do guia: só aparece o primeiro da lista.
        var sport = await repository.SportNowAsync(guide, now, 5);
        var (channel, program) = Assert.Single(sport);
        Assert.Equal(1L, channel.StreamId);
        Assert.Equal("Liga Portugal.", await repository.DescriptionAsync(program));
        Assert.Equal("epgCoverage favorites=0/0 visible=2/3 archiveFavorites=0 archiveVisible=0", await repository.CoverageLineAsync());

        now += 12L * 60 * 60 * 1000;
        Assert.True(await repository.IsRefreshDueAsync(Url));
    }

    [Fact]
    public async Task GuiaSemCompressaoTambemServe()
    {
        await SyncChannels();
        respond = _ => Ok(Encoding.UTF8.GetBytes(XmltvTests.Sample));

        var report = await repository.RefreshAsync(Url);

        Assert.Equal(2, report.Channels);
    }

    [Fact]
    public async Task RelinkDepoisDaSincronizacaoDosCanais()
    {
        respond = _ => Ok(Encoding.UTF8.GetBytes(XmltvTests.Sample));
        var first = await repository.RefreshAsync(Url);
        Assert.Equal(new EpgLinkReport(0, 0, 0), first.Link);
        Assert.True((await repository.LoadGuideAsync()).IsEmpty);

        await SyncChannels();
        var link = await repository.RelinkAsync();

        Assert.Equal(new EpgLinkReport(1, 1, 1), link);
        Assert.False((await repository.LoadGuideAsync()).IsEmpty);
    }

    [Fact]
    public async Task LimparApagaOGuia()
    {
        await SyncChannels();
        respond = _ => Ok(Encoding.UTF8.GetBytes(XmltvTests.Sample));
        await repository.RefreshAsync(Url);

        await repository.ClearAsync();

        Assert.True((await repository.LoadGuideAsync()).IsEmpty);
    }

    [Fact]
    public async Task SemEnderecoNaoHaQueAtualizar() => Assert.False(await repository.IsRefreshDueAsync(" "));

    [Theory]
    [InlineData("ftp://example.test/guide.xml")]
    [InlineData("example.test/guide.xml")]
    public async Task EnderecoInvalido(string url) => Assert.Equal("invalid address", await Failure(url));

    [Fact]
    public async Task RespostaDeErroDoServidor()
    {
        respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        Assert.Equal("http 404", await Failure(Url));
    }

    [Fact]
    public async Task GuiaVazio()
    {
        respond = _ => Ok(Encoding.UTF8.GetBytes("<tv></tv>"));
        Assert.Equal("empty", await Failure(Url));
    }

    [Fact]
    public async Task GuiaPartido()
    {
        respond = _ => Ok(Encoding.UTF8.GetBytes("<tv><channel id=\"a\">"));
        Assert.Equal("malformed", await Failure(Url));
    }

    [Fact]
    public async Task FalhasDeRedeTemUmCodigoFixo()
    {
        respond = _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no such host " + Url);
        Assert.Equal("network dns", await Failure(Url));

        respond = _ => throw new TaskCanceledException("timeout", new TimeoutException());
        Assert.Equal("network timeout", await Failure(Url));

        respond = _ => throw new HttpRequestException(
            HttpRequestError.ConnectionError,
            "refused",
            new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
        Assert.Equal("network connect", await Failure(Url));
    }

    [Fact]
    public async Task CancelarNaoEUmaFalhaDoGuia()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        respond = _ => Ok(Encoding.UTF8.GetBytes(XmltvTests.Sample));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.RefreshAsync(Url, cancel.Token));
    }

    private async Task<string> Failure(string url)
    {
        var e = await Assert.ThrowsAsync<EpgException>(() => repository.RefreshAsync(url));
        Assert.DoesNotContain("example", e.Message);
        return e.Reason;
    }

    private async Task SyncChannels()
    {
        source.Categories = [new XtreamCategory("a", "Desporto")];
        source.Channels =
        [
            new LiveChannel(1, 1, "Sport TV 1 HD", "a", null, "SportTV1.pt"),
            new LiveChannel(2, 2, "VO: Sport TV 1 ᴴᴰ", "a", null, null),
            new LiveChannel(3, 3, "Sem guia", "a", null, null),
        ];
        await new LibraryRepository(test.Database, source, () => now).SyncAsync(new XtreamCredentials("http://example.test", "u", "p"));
    }

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(data);
        }
        return output.ToArray();
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
