using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class WebLoginTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public WebLoginTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task HealthEndpoint_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsOkAndToken()
    {
        var response = await _client.PostAsJsonAsync("/api/login", new
        {
            username = "admin",
            password = "password123"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<LoginResponseDto>();

        Assert.NotNull(body);
        Assert.Equal("admin", body!.Username);
        Assert.False(string.IsNullOrWhiteSpace(body.Token));
        Assert.Equal("Login successful.", body.Message);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        var response = await _client.PostAsJsonAsync("/api/login", new
        {
            username = "admin",
            password = "wrong"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithMissingFields_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/login", new
        {
            username = "",
            password = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed class LoginResponseDto
    {
        public string Message { get; set; } = "";
        public string Token { get; set; } = "";
        public string Username { get; set; } = "";
    }
}