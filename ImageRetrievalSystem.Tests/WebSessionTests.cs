using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class WebSessionTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public WebSessionTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Session_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/session");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_WithValidToken_ReturnsOk()
    {
        var token = await LoginAndGetTokenAsync();

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        request.Headers.Add("X-Auth-Token", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<SessionResponseDto>();

        Assert.NotNull(body);
        Assert.True(body!.Authenticated);
        Assert.Equal("admin", body.Username);
    }

    [Fact]
    public async Task Logout_RemovesSession()
    {
        var token = await LoginAndGetTokenAsync();

        var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/logout");
        logoutRequest.Headers.Add("X-Auth-Token", token);

        var logoutResponse = await _client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

        var sessionRequest = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        sessionRequest.Headers.Add("X-Auth-Token", token);

        var sessionResponse = await _client.SendAsync(sessionRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, sessionResponse.StatusCode);
    }

    private async Task<string> LoginAndGetTokenAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/login", new
        {
            username = "admin",
            password = "password123"
        });

        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body!.Token));

        return body.Token;
    }

    private sealed class LoginResponseDto
    {
        public string Message { get; set; } = "";
        public string Token { get; set; } = "";
        public string Username { get; set; } = "";
    }

    private sealed class SessionResponseDto
    {
        public bool Authenticated { get; set; }
        public string Username { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
    }
}
