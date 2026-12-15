using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class XtreamExceptionTest
{
    [Fact]
    public void OsMotivosSaoCodigosFixos()
    {
        Assert.Equal("network", new XtreamException.Network().Reason);
        Assert.Equal("timeout", new XtreamException.Timeout().Reason);
        Assert.Equal("invalid_credentials", new XtreamException.InvalidCredentials().Reason);
        Assert.Equal("account_inactive", new XtreamException.AccountInactive("Expired").Reason);
        Assert.Equal("server_error_503", new XtreamException.ServerError(503).Reason);
        Assert.Equal("malformed_response", new XtreamException.MalformedResponse().Reason);
        Assert.Equal("empty_library", new XtreamException.EmptyLibrary().Reason);
    }
}
