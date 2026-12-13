using System.Text;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class XtreamParserTest
{
    [Fact]
    public void LeContaComCamposEmTexto()
    {
        var account = XtreamParser.ParseAccount(
            """
            {"user_info":{"auth":1,"status":"Active","exp_date":"1893456000","active_cons":"0",
            "max_connections":"2","allowed_output_formats":["m3u8","ts"]},
            "server_info":{"url":"example.test"}}
            """);
        Assert.Equal("Active", account.Status);
        Assert.Equal(1893456000L, account.ExpiresAtEpochSeconds);
        Assert.Equal(2, account.MaxConnections);
        Assert.Equal(0, account.ActiveConnections);
        Assert.Equal(new[] { "m3u8", "ts" }, account.AllowedFormats);
    }

    [Fact]
    public void LeContaComCamposNumericosENulos()
    {
        var account = XtreamParser.ParseAccount(
            """{"user_info":{"auth":"1","status":"Active","exp_date":null,"active_cons":1,"max_connections":1}}""");
        Assert.Null(account.ExpiresAtEpochSeconds);
        Assert.Equal(1, account.ActiveConnections);
        Assert.Empty(account.AllowedFormats);
    }

    [Fact]
    public void FormatosPermitidosFicamEmMinusculas()
    {
        var account = XtreamParser.ParseAccount(
            """{"user_info":{"auth":1,"status":"active","allowed_output_formats":["M3U8",null,"TS"]}}""");
        Assert.Equal("active", account.Status);
        Assert.Equal(new[] { "m3u8", "ts" }, account.AllowedFormats);
    }

    [Fact]
    public void AuthAZeroSaoCredenciaisInvalidas()
    {
        Assert.Throws<XtreamException.InvalidCredentials>(() => XtreamParser.ParseAccount("""{"user_info":{"auth":0}}"""));
    }

    [Fact]
    public void ContaExpiradaIndicaOEstado()
    {
        var error = Assert.Throws<XtreamException.AccountInactive>(
            () => XtreamParser.ParseAccount("""{"user_info":{"auth":1,"status":"Expired"}}"""));
        Assert.Equal("Expired", error.Status);
    }

    [Fact]
    public void RespostaDeLoginEmListaEInvalida()
    {
        Assert.Throws<XtreamException.MalformedResponse>(() => XtreamParser.ParseAccount("[]"));
    }

    [Fact]
    public void RespostaDeLoginQueNaoEJsonEInvalida()
    {
        Assert.Throws<XtreamException.MalformedResponse>(() => XtreamParser.ParseAccount("<html>erro</html>"));
    }

    [Fact]
    public void RespostaDeLoginSemUserInfoEInvalida()
    {
        Assert.Throws<XtreamException.MalformedResponse>(() => XtreamParser.ParseAccount("""{"user_info":null}"""));
    }

    [Fact]
    public void LeCategoriasComIdNumericoOuEmTextoEIgnoraIncompletas()
    {
        var categories = XtreamParser.ParseCategories(
            """
            [{"category_id":"1","category_name":"Futebol","parent_id":0},
             {"category_id":2,"category_name":"Motores"},
             {"category_id":null,"category_name":"Sem id"},
             {"category_id":"4","category_name":""}]
            """);
        Assert.Equal(new[] { new XtreamCategory("1", "Futebol"), new XtreamCategory("2", "Motores") }, categories);
    }

    [Fact]
    public void CategoriasQueNaoSaoListaSaoInvalidas()
    {
        Assert.Throws<XtreamException.MalformedResponse>(() => XtreamParser.ParseCategories("""{"user_info":{}}"""));
    }

    [Fact]
    public async Task LeCanaisComVariacoesDeFormato()
    {
        var channels = await ParseChannels(
            """
            [{"num":1,"name":"Canal Um","stream_type":"live","stream_id":101,"stream_icon":"http://example.test/1.png",
              "epg_channel_id":"um.pt","category_id":"1"},
             {"num":"2","name":"Canal Dois","stream_type":"created_live","stream_id":"102","stream_icon":"",
              "epg_channel_id":null,"category_id":2},
             {"name":"Canal Três","stream_id":103,"category_id":[]}]
            """);
        Assert.Equal(new[] { 101L, 102L, 103L }, channels.Select(c => c.StreamId));
        Assert.Equal(1, channels[0].Number);
        Assert.Equal("um.pt", channels[0].EpgChannelId);
        Assert.Equal(2, channels[1].Number);
        Assert.Null(channels[1].IconUrl);
        Assert.Null(channels[1].EpgChannelId);
        Assert.Equal("2", channels[1].CategoryId);
        Assert.Null(channels[2].Number);
        Assert.Null(channels[2].CategoryId);
    }

    [Fact]
    public async Task IgnoraCanaisSemIdOuNomeETiposQueNaoSaoEmDireto()
    {
        var channels = await ParseChannels(
            """
            [{"name":"Sem id","stream_type":"live"},
             {"stream_id":1,"stream_type":"live"},
             {"name":"Filme","stream_id":2,"stream_type":"movie"},
             {"name":"Rádio","stream_id":3,"stream_type":"radio_streams"},
             {"name":"Válido","stream_id":"abc"},
             {"name":"Válido","stream_id":4}]
            """);
        Assert.Equal(new[] { 4L }, channels.Select(c => c.StreamId));
    }

    [Fact]
    public async Task LeOsDiasDeArquivoSoQuandoOCanalTemArquivo()
    {
        var channels = await ParseChannels(
            """
            [{"stream_id":1,"name":"A","tv_archive":1,"tv_archive_duration":"7"},
             {"stream_id":2,"name":"B","tv_archive":"0","tv_archive_duration":3},
             {"stream_id":3,"name":"C"}]
            """);
        Assert.Equal(new int?[] { 7, null, null }, channels.Select(c => c.ArchiveDays));
    }

    [Fact]
    public async Task ListaVaziaNaoDaCanais()
    {
        Assert.Empty(await ParseChannels("[]"));
    }

    [Fact]
    public async Task CanaisQueNaoSaoListaSaoInvalidos()
    {
        await Assert.ThrowsAsync<XtreamException.MalformedResponse>(() => ParseChannels("""{"user_info":{"auth":0}}"""));
        await Assert.ThrowsAsync<XtreamException.MalformedResponse>(() => ParseChannels("<html>erro</html>"));
        await Assert.ThrowsAsync<XtreamException.MalformedResponse>(() => ParseChannels("[1,2]"));
    }

    [Fact]
    public void ValoresFlexiveisViramTexto()
    {
        Assert.Equal("12", Flex("12"));
        Assert.Equal("1.5", Flex("1.5"));
        Assert.Equal("texto", Flex("\"texto\""));
        Assert.Equal("1", Flex("true"));
        Assert.Equal("0", Flex("false"));
        Assert.Equal("", Flex("null"));
        Assert.Equal("", Flex("[]"));
        Assert.Equal("", Flex("{}"));
        Assert.Null(XtreamParser.Clean("  null "));
        Assert.Null(XtreamParser.Clean("   "));
        Assert.Equal("a", XtreamParser.Clean(" a "));
    }

    private static string Flex(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return XtreamParser.Flex(document.RootElement);
    }

    private static Task<List<LiveChannel>> ParseChannels(string text) =>
        XtreamStreams.Collect(stream => XtreamParser.Channels(stream), text);
}

/// <summary>Lê uma sequência do parser a partir de texto, como faria a resposta do servidor.</summary>
internal static class XtreamStreams
{
    public static async Task<List<T>> Collect<T>(Func<Stream, IAsyncEnumerable<T>> parse, string text)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var items = new List<T>();
        await foreach (var item in parse(stream)) items.Add(item);
        return items;
    }
}
