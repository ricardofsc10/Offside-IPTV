using Offside.Core.Accounts;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Accounts;

public sealed class LoginInputTest
{
    private static LoginInput Input(LoginMode mode, string server, string username = "", string password = "") =>
        new(mode, Name: "", Server: server, Username: username, Password: password, HideNewCategories: false);

    [Fact]
    public void OLinkM3uChegaSozinho()
    {
        const string link = "http://tv.example:8080/get.php?username=test&password=example&type=m3u_plus&output=ts";
        Assert.Equal(
            new XtreamCredentials("http://tv.example:8080", "test", "example"),
            LoginRules.CredentialsFrom(Input(LoginMode.M3u, link)));
    }

    [Fact]
    public void NoModoM3uUmLinkSemCredenciaisNaoServeMesmoComCamposEscondidosPreenchidos()
    {
        Assert.Null(LoginRules.CredentialsFrom(Input(LoginMode.M3u, "http://tv.example:8080", "test", "example")));
    }

    [Fact]
    public void NoModoDeServidorOsCamposContam()
    {
        Assert.Equal(
            new XtreamCredentials("http://tv.example:8080", "test", "example"),
            LoginRules.CredentialsFrom(Input(LoginMode.Xtream, "tv.example:8080/", " test ", "example")));
        Assert.Null(LoginRules.CredentialsFrom(Input(LoginMode.Xtream, "tv.example:8080", "test", "")));
    }

    [Fact]
    public void NoModoDeServidorOsCamposVaziosVemDoLink()
    {
        const string link = "http://tv.example:8080/get.php?username=test&password=example";
        Assert.Equal(
            new XtreamCredentials("http://tv.example:8080", "test", "example"),
            LoginRules.CredentialsFrom(Input(LoginMode.Xtream, link)));
    }

    [Fact]
    public void OToStringNaoMostraAPassword()
    {
        Assert.DoesNotContain("example", Input(LoginMode.Xtream, "tv.example", "test", "example").ToString());
    }
}
