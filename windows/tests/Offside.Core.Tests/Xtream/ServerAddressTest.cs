using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class ServerAddressTest
{
    [Fact]
    public void SemEsquemaAssumeHttp()
    {
        Assert.Equal("http://example.test:8080", ServerAddress.Normalize("example.test:8080"));
    }

    [Fact]
    public void MantemHttpsERetiraEspacosEBarras()
    {
        Assert.Equal("https://example.test", ServerAddress.Normalize("  https://example.test/  "));
    }

    [Fact]
    public void RetiraPlayerApiEParametros()
    {
        Assert.Equal(
            "http://example.test:8080",
            ServerAddress.Normalize("http://example.test:8080/player_api.php?username=test&password=test"));
    }

    [Fact]
    public void RetiraOGuiaEOFragmento()
    {
        Assert.Equal("http://example.test", ServerAddress.Normalize("http://example.test/xmltv.php#guia"));
    }

    [Fact]
    public void MantemSubpasta()
    {
        Assert.Equal("http://example.test/painel", ServerAddress.Normalize("http://example.test/painel/"));
    }

    [Fact]
    public void RejeitaEnderecosInvalidos()
    {
        Assert.Null(ServerAddress.Normalize(""));
        Assert.Null(ServerAddress.Normalize("   "));
        Assert.Null(ServerAddress.Normalize("ftp://example.test"));
        Assert.Null(ServerAddress.Normalize("não é um servidor"));
    }

    [Fact]
    public void LeOServidorEAContaDeUmLinkM3u()
    {
        const string link = "http://example.test:8080/get.php?username=test&password=test%26more&type=m3u_plus&output=ts";
        Assert.Equal("http://example.test:8080", ServerAddress.Normalize(link));
        Assert.Equal(("test", "test&more"), ServerAddress.CredentialsIn(link));
    }

    [Fact]
    public void OMaisNoLinkContaComoEspaco()
    {
        const string link = "http://example.test/get.php?username=test&password=test+example";
        Assert.Equal(("test", "test example"), ServerAddress.CredentialsIn(link));
    }

    [Fact]
    public void SemUtilizadorEPasswordNaoHaContaNoLink()
    {
        Assert.Null(ServerAddress.CredentialsIn("http://example.test:8080"));
        Assert.Null(ServerAddress.CredentialsIn("http://example.test/get.php?username=test"));
    }
}
