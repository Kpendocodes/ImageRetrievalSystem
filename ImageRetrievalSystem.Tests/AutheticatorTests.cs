using ImageRetrievalSystem.Server;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class AuthenticatorTests
{
    [Fact]
    public void Register_ThenAuthenticate_WithValidCredentials_Succeeds()
    {
        var auth = new Authenticator();
        auth.Register("riya", "pass123");

        var result = auth.Authenticate("riya", "pass123");

        Assert.True(result.IsAuthenticated);
        Assert.Equal("Authenticated.", result.Message);
        Assert.NotNull(result.Session);
        Assert.Equal("riya", result.Session!.Username);
        Assert.False(string.IsNullOrWhiteSpace(result.Session.Token));
    }

    [Fact]
    public void Authenticate_WithUnknownUser_Fails()
    {
        var auth = new Authenticator();

        var result = auth.Authenticate("unknown", "pass123");

        Assert.False(result.IsAuthenticated);
        Assert.Null(result.Session);
        Assert.Equal("Invalid username or password.", result.Message);
    }

    [Fact]
    public void Authenticate_WithWrongPassword_Fails()
    {
        var auth = new Authenticator(("riya", "correctpass"));

        var result = auth.Authenticate("riya", "wrongpass");

        Assert.False(result.IsAuthenticated);
        Assert.Null(result.Session);
        Assert.Equal("Invalid username or password.", result.Message);
    }

    [Fact]
    public void ValidateToken_AfterSuccessfulLogin_ReturnsTrue()
    {
        var auth = new Authenticator(("riya", "pass123"));
        var result = auth.Authenticate("riya", "pass123");

        var ok = auth.ValidateToken(result.Session!.Token, out var session);

        Assert.True(ok);
        Assert.NotNull(session);
        Assert.Equal("riya", session!.Username);
        Assert.Equal(result.Session.Token, session.Token);
    }

    [Fact]
    public void ValidateToken_WithNullOrWhitespace_ReturnsFalse()
    {
        var auth = new Authenticator();

        Assert.False(auth.ValidateToken(null, out _));
        Assert.False(auth.ValidateToken("", out _));
        Assert.False(auth.ValidateToken("   ", out _));
    }

    [Fact]
    public void RevokeToken_RemovesExistingToken()
    {
        var auth = new Authenticator(("riya", "pass123"));
        var result = auth.Authenticate("riya", "pass123");
        var token = result.Session!.Token;

        var revoked = auth.RevokeToken(token);
        var stillValid = auth.ValidateToken(token, out _);

        Assert.True(revoked);
        Assert.False(stillValid);
    }

    [Fact]
    public void RevokeToken_WithInvalidToken_ReturnsFalse()
    {
        var auth = new Authenticator();

        Assert.False(auth.RevokeToken(null));
        Assert.False(auth.RevokeToken(""));
        Assert.False(auth.RevokeToken("missing-token"));
    }
}