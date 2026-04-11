using Microsoft.Extensions.FileProviders;
using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// Serve <repo-root>/data at /data/*
var repoRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, ".."));
var dataDir = Path.Combine(repoRoot, "data");
Directory.CreateDirectory(dataDir);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(dataDir),
    RequestPath = "/data"
});

var sessions = new ConcurrentDictionary<string, SessionInfo>(StringComparer.Ordinal);

// Demo credentials
const string DemoUsername = "admin";
const string DemoPassword = "password123";

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    dataDirectory = dataDir
}));

app.MapPost("/api/login", (LoginRequest req) =>
{
    if (req is null ||
        string.IsNullOrWhiteSpace(req.Username) ||
        string.IsNullOrWhiteSpace(req.Password))
    {
        return Results.BadRequest(new { message = "Username and password are required." });
    }

    if (!string.Equals(req.Username, DemoUsername, StringComparison.Ordinal) ||
        !string.Equals(req.Password, DemoPassword, StringComparison.Ordinal))
    {
        return Results.Unauthorized();
    }

    var token = Guid.NewGuid().ToString("N");
    sessions[token] = new SessionInfo(req.Username.Trim(), DateTime.UtcNow);

    return Results.Ok(new
    {
        message = "Login successful.",
        token,
        username = req.Username.Trim()
    });
});

app.MapPost("/api/logout", (HttpRequest httpRequest) =>
{
    var token = ReadToken(httpRequest);

    if (!string.IsNullOrWhiteSpace(token))
    {
        sessions.TryRemove(token, out _);
    }

    return Results.Ok(new { message = "Logged out." });
});

app.MapGet("/api/session", (HttpRequest httpRequest) =>
{
    var token = ReadToken(httpRequest);

    if (string.IsNullOrWhiteSpace(token) || !sessions.TryGetValue(token, out var session))
    {
        return Results.Unauthorized();
    }

    return Results.Ok(new
    {
        authenticated = true,
        username = session.Username,
        createdUtc = session.CreatedUtc
    });
});

app.MapPost("/api/search", (HttpRequest httpRequest, SearchRequest req) =>
{
    var token = ReadToken(httpRequest);

    if (string.IsNullOrWhiteSpace(token) || !sessions.ContainsKey(token))
    {
        return Results.Unauthorized();
    }

    if (req is null || string.IsNullOrWhiteSpace(req.Query))
    {
        return Results.BadRequest(new { message = "Query is required." });
    }

    var query = req.Query.Trim();
    var max = req.MaxResults is <= 0 or > 200 ? 50 : req.MaxResults;

    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
    };

    IEnumerable<FileInfo> files = Directory.EnumerateFiles(dataDir, "*", SearchOption.TopDirectoryOnly)
        .Select(path => new FileInfo(path))
        .Where(f => allowed.Contains(f.Extension))
        .Where(f => f.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

    if (!string.IsNullOrWhiteSpace(req.FileType) &&
        !string.Equals(req.FileType, "all", StringComparison.OrdinalIgnoreCase))
    {
        var desiredType = req.FileType.StartsWith(".")
            ? req.FileType
            : "." + req.FileType;

        files = files.Where(f => f.Extension.Equals(desiredType, StringComparison.OrdinalIgnoreCase));
    }

    files = (req.SortBy ?? "name").ToLowerInvariant() switch
    {
        "newest" => files.OrderByDescending(f => f.LastWriteTimeUtc),
        "oldest" => files.OrderBy(f => f.LastWriteTimeUtc),
        "name_desc" => files.OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase),
        _ => files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
    };

    var results = files
        .Take(max)
        .Select(f => new
        {
            id = f.Name,
            fileName = f.Name,
            url = "/data/" + Uri.EscapeDataString(f.Name),
            fileType = f.Extension.ToLowerInvariant(),
            sizeBytes = f.Length,
            modifiedUtc = f.LastWriteTimeUtc
        })
        .ToArray();

    return Results.Ok(new
    {
        query,
        count = results.Length,
        results
    });
});

app.Run();

static string? ReadToken(HttpRequest request)
{
    if (request.Headers.TryGetValue("X-Auth-Token", out var values))
    {
        return values.FirstOrDefault();
    }

    return null;
}

public sealed record LoginRequest(string Username, string Password);

public sealed record SearchRequest(
    string Query,
    int MaxResults = 50,
    string FileType = "all",
    string SortBy = "name"
);

public sealed record SessionInfo(string Username, DateTime CreatedUtc);

public partial class Program { }