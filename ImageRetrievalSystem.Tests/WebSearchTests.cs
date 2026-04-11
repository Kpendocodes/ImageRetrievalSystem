using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class WebSearchTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly string _repoDataFolder;

    public WebSearchTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();

        var testProjectDir = AppContext.BaseDirectory;
        var solutionRoot = Path.GetFullPath(Path.Combine(testProjectDir, "..", "..", "..", ".."));
        _repoDataFolder = Path.Combine(solutionRoot, "data");

        Directory.CreateDirectory(_repoDataFolder);
    }

    [Fact]
    public async Task Search_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.PostAsJsonAsync("/api/search", new
        {
            query = "cat",
            maxResults = 10,
            fileType = "all",
            sortBy = "name"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Search_WithEmptyQuery_ReturnsBadRequest()
    {
        var token = await LoginAndGetTokenAsync();

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/search");
        request.Headers.Add("X-Auth-Token", token);
        request.Content = JsonContent.Create(new
        {
            query = "",
            maxResults = 10,
            fileType = "all",
            sortBy = "name"
        });

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_WithValidTokenAndMatchingImage_ReturnsResults()
    {
        var token = await LoginAndGetTokenAsync();

        var fileName = $"cat-test-{Guid.NewGuid():N}.jpg";
        var filePath = Path.Combine(_repoDataFolder, fileName);

        try
        {
            await File.WriteAllBytesAsync(filePath, new byte[] { 1, 2, 3, 4, 5 });

            var request = new HttpRequestMessage(HttpMethod.Post, "/api/search");
            request.Headers.Add("X-Auth-Token", token);
            request.Content = JsonContent.Create(new
            {
                query = "cat-test",
                maxResults = 10,
                fileType = ".jpg",
                sortBy = "name"
            });

            var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadFromJsonAsync<SearchResponseDto>();

            Assert.NotNull(body);
            Assert.True(body!.Count >= 1);
            Assert.Contains(body.Results, r => r.FileName == fileName);
        }
        finally
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
    }

    [Fact]
    public async Task Search_FileTypeFilter_ExcludesOtherExtensions()
    {
        var token = await LoginAndGetTokenAsync();

        var jpgName = $"filter-test-{Guid.NewGuid():N}.jpg";
        var pngName = $"filter-test-{Guid.NewGuid():N}.png";

        var jpgPath = Path.Combine(_repoDataFolder, jpgName);
        var pngPath = Path.Combine(_repoDataFolder, pngName);

        try
        {
            await File.WriteAllBytesAsync(jpgPath, new byte[] { 1, 2, 3 });
            await File.WriteAllBytesAsync(pngPath, new byte[] { 4, 5, 6 });

            var request = new HttpRequestMessage(HttpMethod.Post, "/api/search");
            request.Headers.Add("X-Auth-Token", token);
            request.Content = JsonContent.Create(new
            {
                query = "filter-test",
                maxResults = 20,
                fileType = ".jpg",
                sortBy = "name"
            });

            var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadFromJsonAsync<SearchResponseDto>();

            Assert.NotNull(body);
            Assert.Contains(body!.Results, r => r.FileName == jpgName);
            Assert.DoesNotContain(body.Results, r => r.FileName == pngName);
        }
        finally
        {
            if (File.Exists(jpgPath))
                File.Delete(jpgPath);
            if (File.Exists(pngPath))
                File.Delete(pngPath);
        }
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

    private sealed class SearchResponseDto
    {
        public string Query { get; set; } = "";
        public int Count { get; set; }
        public SearchResultDto[] Results { get; set; } = Array.Empty<SearchResultDto>();
    }

    private sealed class SearchResultDto
    {
        public string Id { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Url { get; set; } = "";
        public string FileType { get; set; } = "";
        public long SizeBytes { get; set; }
        public DateTime ModifiedUtc { get; set; }
    }
}