using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class XtreamClientTest
{
    private readonly FakeHttpHandler server = new();
    private readonly XtreamClient client;
    private readonly XtreamCredentials credentials = new("http://example.test", "test", "a b/c");

    public XtreamClientTest()
    {
        client = new XtreamClient(server.Client(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task LoginEnviaAsCredenciaisCodificadas()
    {
        server.Enqueue(200, """{"user_info":{"auth":1,"status":"Active"}}""");
        await client.LoginAsync(credentials);
        var url = Assert.Single(server.Requests);
        Assert.Equal("/player_api.php", url.AbsolutePath);
        Assert.Equal("test", FakeHttpHandler.Query(url, "username"));
        Assert.Equal("a b/c", FakeHttpHandler.Query(url, "password"));
        Assert.Null(FakeHttpHandler.Query(url, "action"));
    }

    [Fact]
    public async Task Http401SaoCredenciaisInvalidas()
    {
        server.Enqueue(401);
        await Assert.ThrowsAsync<XtreamException.InvalidCredentials>(() => client.LoginAsync(credentials));
    }

    [Fact]
    public async Task Http403SaoCredenciaisInvalidas()
    {
        server.Enqueue(403);
        await Assert.ThrowsAsync<XtreamException.InvalidCredentials>(() => client.CategoriesAsync(credentials));
    }

    [Fact]
    public async Task Http500EErroDoServidor()
    {
        server.Enqueue(500);
        var error = await Assert.ThrowsAsync<XtreamException.ServerError>(() => client.LoginAsync(credentials));
        Assert.Equal(500, error.Code);
    }

    [Fact]
    public async Task ServidorInacessivelEErroDeRede()
    {
        server.EnqueueNetworkError();
        await Assert.ThrowsAsync<XtreamException.Network>(() => client.LoginAsync(credentials));
    }

    [Fact]
    public async Task EnderecoInvalidoEErroDeRede()
    {
        await Assert.ThrowsAsync<XtreamException.Network>(
            () => client.LoginAsync(credentials with { Server = "não é um servidor" }));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SemRespostaDaTimeout()
    {
        server.EnqueueHang();
        await Assert.ThrowsAsync<XtreamException.Timeout>(() => client.LoginAsync(credentials));
    }

    [Fact]
    public async Task OTimeoutDoHttpClientDaTimeout()
    {
        server.EnqueueTimeout();
        await Assert.ThrowsAsync<XtreamException.Timeout>(() => client.LoginAsync(credentials));
    }

    [Fact]
    public async Task CancelarNaoEUmTimeout()
    {
        server.EnqueueHang();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var slowClient = new XtreamClient(server.Client(TimeSpan.FromSeconds(30)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slowClient.LoginAsync(credentials, cancel.Token));
    }

    [Fact]
    public async Task LeCanaisPorLotesEDevolveOTotal()
    {
        server.Enqueue(200, JsonList(5, i => "{\"name\":\"Canal " + i + "\",\"stream_id\":" + i + "}"));
        var batches = new List<int>();
        var total = await client.ForEachChannelBatchAsync(credentials, 2, batch =>
        {
            batches.Add(batch.Count);
            return Task.CompletedTask;
        });
        Assert.Equal(5, total);
        Assert.Equal(new[] { 2, 2, 1 }, batches);
        Assert.Equal("get_live_streams", FakeHttpHandler.Query(server.Requests[0], "action"));
    }

    [Fact]
    public async Task CanaisQueNaoSaoListaDaoRespostaInvalida()
    {
        server.Enqueue(200, """{"user_info":{"auth":0}}""");
        await Assert.ThrowsAsync<XtreamException.MalformedResponse>(
            () => client.ForEachChannelBatchAsync(credentials, XtreamClient.DefaultBatchSize, _ => Task.CompletedTask));
    }

    [Fact]
    public void UrlDoStreamTemCredenciaisCodificadasEExtensaoCerta()
    {
        var base8080 = credentials with { Server = "http://example.test:8080" };
        Assert.Equal("http://example.test:8080/live/test/a%20b%2Fc/7.ts", client.StreamUrl(base8080, 7, StreamFormat.MpegTs));
        Assert.Equal("http://example.test:8080/live/test/a%20b%2Fc/7.m3u8", client.StreamUrl(base8080, 7, StreamFormat.Hls));
    }

    [Fact]
    public void UrlDeFilmeEEpisodioUsaAPastaEAExtensaoDeCadaUm()
    {
        var base8080 = credentials with { Server = "http://example.test:8080" };
        Assert.Equal(
            "http://example.test:8080/movie/test/a%20b%2Fc/201.mkv",
            client.MediaUrl(base8080, MediaKind.Movie, 201, "mkv"));
        Assert.Equal(
            "http://example.test:8080/series/test/a%20b%2Fc/1001.mp4",
            client.MediaUrl(base8080, MediaKind.Episode, 1001, "mp4"));
    }

    [Fact]
    public void UrlMantemASubpastaDoServidor()
    {
        var withPath = credentials with { Server = "http://example.test/painel" };
        Assert.Equal("http://example.test/painel/live/test/a%20b%2Fc/7.ts", client.StreamUrl(withPath, 7, StreamFormat.MpegTs));
    }

    [Fact]
    public async Task LeFilmesESeriesPorLotesComAAcaoCerta()
    {
        server.Enqueue(200, JsonList(3, i => "{\"name\":\"Filme " + i + "\",\"stream_id\":" + i + "}"));
        server.Enqueue(200, JsonList(4, i => "{\"name\":\"Série " + i + "\",\"series_id\":" + i + "}"));
        Assert.Equal(3, await client.ForEachMovieBatchAsync(credentials, 2, _ => Task.CompletedTask));
        Assert.Equal(4, await client.ForEachSeriesBatchAsync(credentials, 2, _ => Task.CompletedTask));
        Assert.Equal("get_vod_streams", FakeHttpHandler.Query(server.Requests[0], "action"));
        Assert.Equal("get_series", FakeHttpHandler.Query(server.Requests[1], "action"));
    }

    [Fact]
    public async Task PedeAsCategoriasDeFilmesEDeSeries()
    {
        server.Enqueue(200, """[{"category_id":"1","category_name":"Ação"}]""");
        server.Enqueue(200, """[{"category_id":"1","category_name":"Drama"}]""");
        Assert.Equal(new[] { new XtreamCategory("1", "Ação") }, await client.MovieCategoriesAsync(credentials));
        Assert.Equal(new[] { new XtreamCategory("1", "Drama") }, await client.SeriesCategoriesAsync(credentials));
        Assert.Equal("get_vod_categories", FakeHttpHandler.Query(server.Requests[0], "action"));
        Assert.Equal("get_series_categories", FakeHttpHandler.Query(server.Requests[1], "action"));
    }

    [Fact]
    public async Task PedeOsEpisodiosEODetalhePeloId()
    {
        server.Enqueue(200, """{"episodes":{"1":[{"id":"5","episode_num":1}]}}""");
        server.Enqueue(200, """{"info":{"plot":"Resumo"}}""");
        Assert.Equal(new[] { 5L }, (await client.SeriesEpisodesAsync(credentials, 42)).Select(e => e.Id));
        Assert.Equal("Resumo", (await client.MovieInfoAsync(credentials, 43)).Plot);
        var episodes = server.Requests[0];
        Assert.Equal("get_series_info", FakeHttpHandler.Query(episodes, "action"));
        Assert.Equal("42", FakeHttpHandler.Query(episodes, "series_id"));
        var info = server.Requests[1];
        Assert.Equal("get_vod_info", FakeHttpHandler.Query(info, "action"));
        Assert.Equal("43", FakeHttpHandler.Query(info, "vod_id"));
    }

    [Fact]
    public async Task OProbeLeOsPrimeirosBytesDoCanal()
    {
        server.Enqueue(200, "#EXTM3U");
        var ms = await client.ProbeStreamAsync(credentials, 7, StreamFormat.Hls);
        Assert.True(ms >= 0);
        Assert.Equal("/live/test/a%20b%2Fc/7.m3u8", server.Requests[0].AbsolutePath);
    }

    [Fact]
    public async Task UmCanalSemDadosEUmaRespostaInvalida()
    {
        server.Enqueue(200, "");
        await Assert.ThrowsAsync<XtreamException.MalformedResponse>(
            () => client.ProbeStreamAsync(credentials, 7, StreamFormat.MpegTs));
    }

    [Fact]
    public async Task CredenciaisNaoAparecemEmToStringNemNosErros()
    {
        Assert.DoesNotContain("test", credentials.ToString());
        server.Enqueue(500);
        var error = Assert.IsAssignableFrom<XtreamException>(await Record.ExceptionAsync(() => client.LoginAsync(credentials)));
        Assert.DoesNotContain("a b/c", error.ToString());
        Assert.Null(error.InnerException);
    }

    private static string JsonList(int count, Func<int, string> item) =>
        "[" + string.Join(",", Enumerable.Range(1, count).Select(item)) + "]";
}
