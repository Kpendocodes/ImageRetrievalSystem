using Microsoft.Extensions.FileProviders;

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

app.MapPost("/api/search", (SearchRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Query))
        return Results.BadRequest(new { message = "Query is required." });

    var query = req.Query.Trim();
    var max = req.MaxResults is <= 0 or > 200 ? 50 : req.MaxResults;

    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
    };

    var results = Directory.EnumerateFiles(dataDir, "*", SearchOption.TopDirectoryOnly)
        .Where(f => allowed.Contains(Path.GetExtension(f)))
        .Select(f => Path.GetFileName(f))
        .Where(name => name.Contains(query, StringComparison.OrdinalIgnoreCase))
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .Take(max)
        .Select(name => new
        {
            id = name,
            fileName = name,
            url = "/data/" + Uri.EscapeDataString(name)
        })
        .ToArray();

    return Results.Ok(new { query, results });
});

app.Run();

public sealed record SearchRequest(string Query, int MaxResults = 50);