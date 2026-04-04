using ImageRetrievalSystem.Server;

namespace Server.Tests;

public sealed class AuthenticatorTests
{
    [Fact]
    public void Authenticate_WithValidCredentials_ReturnsSessionToken()
    {
        var auth = new Authenticator(("demo", "demo123"));

        var result = auth.Authenticate("demo", "demo123");

        Assert.True(result.IsAuthenticated);
        Assert.NotNull(result.Session);
        Assert.False(string.IsNullOrWhiteSpace(result.Session!.Token));
    }

    [Fact]
    public void Authenticate_WithInvalidPassword_Fails()
    {
        var auth = new Authenticator(("demo", "demo123"));

        var result = auth.Authenticate("demo", "wrong");

        Assert.False(result.IsAuthenticated);
        Assert.Null(result.Session);
    }
}
