using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class ConnectionTestTest
{
    private readonly FakeHttpHandler server = new();
    private readonly XtreamClient client;
    private readonly XtreamCredentials credentials = new("http://example.test", "test", "example");

    public ConnectionTestTest()
    {
        client = new XtreamClient(server.Client(TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task EntraContaOsCanaisEAbreOPrimeiroNoFormatoEscolhido()
    {
        server.Enqueue(200, """{"user_info":{"auth":1,"status":"Active","max_connections":"2","active_cons":"1","allowed_output_formats":["m3u8"]}}""");
        server.Enqueue(200, """[{"name":"Um","stream_id":101},{"name":"Dois","stream_id":102}]""");
        server.Enqueue(200, "#EXTM3U");
        IReadOnlyList<string>? offered = null;
        var progress = new List<int>();

        var report = await ConnectionTest.RunAsync(
            client,
            credentials,
            allowed =>
            {
                offered = allowed;
                return StreamFormat.Hls;
            },
            progress.Add);

        Assert.Equal(2, report.Channels);
        Assert.Equal(2, report.Account.MaxConnections);
        Assert.Null(report.StreamError);
        Assert.NotNull(report.StreamMs);
        Assert.Equal(new[] { "m3u8" }, offered);
        Assert.Equal(new[] { 2 }, progress);
        Assert.Equal(3, server.Requests.Count);
        Assert.Equal("/live/test/example/101.m3u8", server.Requests[2].AbsolutePath);
    }

    [Fact]
    public async Task UmCanalQueNaoAbreNaoEscondeQueAContaFunciona()
    {
        server.Enqueue(200, """{"user_info":{"auth":1,"status":"Active"}}""");
        server.Enqueue(200, """[{"name":"Um","stream_id":101}]""");
        server.Enqueue(503);

        var report = await ConnectionTest.RunAsync(client, credentials, _ => StreamFormat.MpegTs);

        Assert.Equal(1, report.Channels);
        Assert.Null(report.StreamMs);
        Assert.IsType<XtreamException.ServerError>(report.StreamError);
    }

    [Fact]
    public async Task SemCanaisEErro()
    {
        server.Enqueue(200, """{"user_info":{"auth":1,"status":"Active"}}""");
        server.Enqueue(200, "[]");
        await Assert.ThrowsAsync<XtreamException.EmptyLibrary>(
            () => ConnectionTest.RunAsync(client, credentials, _ => StreamFormat.MpegTs));
    }

    [Fact]
    public async Task UmaContaInvalidaNaoChegaAosCanais()
    {
        server.Enqueue(200, """{"user_info":{"auth":0}}""");
        await Assert.ThrowsAsync<XtreamException.InvalidCredentials>(
            () => ConnectionTest.RunAsync(client, credentials, _ => StreamFormat.MpegTs));
        Assert.Single(server.Requests);
    }
}
