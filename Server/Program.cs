using System.Net;
using ImageRetrievalSystem.Server;

var ip = ParseIp(args, "--ip", IPAddress.Loopback);
var port = ParsePort(args, "--port", 5051);
var dataDirectory = ResolveDataDirectory(args, "--data");

var endpoint = new IPEndPoint(ip, port);
var logger = new Logger();
var packetHandler = new PacketHandler();
var logDir = ResolveLogDirectory(dataDirectory);
var packetAuditLogger = new PacketAuditLogger("Server", Path.Combine(logDir, "server_packets.log"));
packetHandler.PacketObserved += packetAuditLogger.Log;
var authenticator = new Authenticator(("demo", "demo123"), ("admin", "admin123"));
var listener = new TCPListener(endpoint, packetHandler, authenticator, logger);

listener.ImageRequested += (_, request, _) =>
{
    var lookup = FindImageForRequest(dataDirectory, request.ImageName);
    return Task.FromResult(lookup);
};

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

logger.Info($"Image data directory: {dataDirectory}");
logger.Info($"Demo credentials: demo/demo123, admin/admin123");
logger.Info($"Server packet log: {Path.Combine(logDir, "server_packets.log")}");

await listener.StartAsync(cts.Token);

static IPAddress ParseIp(string[] args, string key, IPAddress fallback)
{
    var value = ReadOption(args, key);
    return value is not null && IPAddress.TryParse(value, out var parsed) ? parsed : fallback;
}

static int ParsePort(string[] args, string key, int fallback)
{
    var value = ReadOption(args, key);
    return value is not null && int.TryParse(value, out var parsed) && parsed is > 0 and <= 65535
        ? parsed
        : fallback;
}

static string ResolveDataDirectory(string[] args, string key)
{
    var value = ReadOption(args, key);
    if (!string.IsNullOrWhiteSpace(value))
    {
        Directory.CreateDirectory(value);
        return Path.GetFullPath(value);
    }

    var current = new DirectoryInfo(AppContext.BaseDirectory);
    while (current is not null)
    {
        var candidate = Path.Combine(current.FullName, "data");
        if (Directory.Exists(candidate))
        {
            return candidate;
        }

        current = current.Parent;
    }

    var fallback = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data"));
    Directory.CreateDirectory(fallback);
    return fallback;
}

static string ResolveLogDirectory(string dataDirectory)
{
    var root = Directory.GetParent(dataDirectory)?.FullName ?? AppContext.BaseDirectory;
    var logDir = Path.Combine(root, "logs");
    Directory.CreateDirectory(logDir);
    return logDir;
}

static string? ReadOption(string[] args, string key)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}

static ImageLookupResult FindImageForRequest(string dataDirectory, string imageName)
{
    if (!Directory.Exists(dataDirectory))
    {
        return ImageLookupResult.NotFound($"Data directory does not exist: {dataDirectory}");
    }

    var query = imageName?.Trim() ?? string.Empty;
    var files = EnumerateAllowedImageFiles(dataDirectory).ToArray();
    if (files.Length == 0)
    {
        return ImageLookupResult.NotFound("No JPEG images >= 1MB are available in the server data directory.");
    }

    var matchedPath = string.IsNullOrWhiteSpace(query)
        ? files[0]
        : FindExactOrPartialMatch(files, query);

    if (matchedPath is null)
    {
        return ImageLookupResult.NotFound($"No image matched request: {imageName}");
    }

    return ImageLookupResult.Found(matchedPath, ResolveContentType(matchedPath));
}

static string? FindExactOrPartialMatch(string[] files, string query)
{
    foreach (var path in files)
    {
        var fileName = Path.GetFileName(path);
        if (string.Equals(fileName, query, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
    }

    foreach (var path in files)
    {
        var fileName = Path.GetFileName(path);
        if (fileName.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
    }

    return null;
}

static IEnumerable<string> EnumerateAllowedImageFiles(string dataDirectory)
{
    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg"
    };

    return Directory.EnumerateFiles(dataDirectory, "*", SearchOption.TopDirectoryOnly)
        .Where(path => allowed.Contains(Path.GetExtension(path)))
        .Where(path =>
        {
            try
            {
                return new FileInfo(path).Length >= 1024 * 1024;
            }
            catch
            {
                return false;
            }
        })
        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
}

static string ResolveContentType(string path)
{
    return Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream"
    };
}
