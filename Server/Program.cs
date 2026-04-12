using System.Net;

namespace ImageRetrievalSystem.Server;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var (host, port) = ParseArgs(args);

        var baseDirectory = AppContext.BaseDirectory;
        var repoRoot = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", ".."));
        var dataDirectory = Path.Combine(repoRoot, "data");
        var logsDirectory = Path.Combine(repoRoot, "logs");
        var packetLogPath = Path.Combine(logsDirectory, "server-packets.log");

        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(logsDirectory);

        using var packetAuditLogger = new PacketAuditLogger(packetLogPath);

        var packetHandler = new PacketHandler(packetAuditLogger, "server");
        var authenticator = new Authenticator(("admin", "password123"));
        var logger = new Logger();
        var endPoint = new IPEndPoint(IPAddress.Parse(host), port);
        var listener = new TCPListener(endPoint, packetHandler, authenticator, logger);

        listener.SearchRequested += (_, request, _) =>
        {
            var imageIds = SearchImageIds(dataDirectory, request);
            return Task.FromResult(new SearchResponse(request.Query, imageIds));
        };

        listener.ImageRequested += (_, request, _) =>
        {
            var transfer = ResolveImageTransfer(dataDirectory, request);
            return Task.FromResult(transfer);
        };

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };

        Console.WriteLine("Image Retrieval TCP Server");
        Console.WriteLine($"Listening on tcp://{host}:{port}");
        Console.WriteLine($"Data directory: {dataDirectory}");
        Console.WriteLine($"Packet log: {packetLogPath}");
        Console.WriteLine("Default credentials: admin / password123");
        Console.WriteLine("Commands: help, quit");

        var serverTask = listener.StartAsync(cts.Token);

        while (!cts.IsCancellationRequested)
        {
            Console.Write("> ");
            var command = Console.ReadLine()?.Trim().ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(command))
            {
                continue;
            }

            switch (command)
            {
                case "help":
                    Console.WriteLine("help  - show commands");
                    Console.WriteLine("quit  - stop server");
                    break;
                case "quit":
                case "exit":
                    cts.Cancel();
                    break;
                default:
                    Console.WriteLine($"Unknown command: {command}");
                    break;
            }
        }

        try
        {
            await serverTask;
        }
        catch (OperationCanceledException)
        {
            // expected on shutdown
        }
    }

    private static (string Host, int Port) ParseArgs(string[] args)
    {
        var host = "127.0.0.1";
        var port = 5055;

        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--host", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                host = args[++i];
                continue;
            }

            if (string.Equals(args[i], "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && int.TryParse(args[++i], out var parsedPort))
            {
                port = parsedPort;
            }
        }

        return (host, port);
    }

    private static string[] SearchImageIds(string dataDirectory, SearchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Array.Empty<string>();
        }

        var maxResults = request.MaxResults <= 0 ? 10 : Math.Min(request.MaxResults, 200);
        var query = request.Query.Trim();
        var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
        };

        return Directory.EnumerateFiles(dataDirectory, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Where(name => allowedExtensions.Contains(Path.GetExtension(name!)))
            .Where(name => name!.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(name => name!)
            .ToArray();
    }

    private static ImageTransferDescriptor? ResolveImageTransfer(string dataDirectory, ImageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ImageId))
        {
            return null;
        }

        var safeFileName = Path.GetFileName(request.ImageId.Trim());
        var filePath = Path.Combine(dataDirectory, safeFileName);
        if (!File.Exists(filePath))
        {
            return null;
        }

        var extension = Path.GetExtension(filePath);
        if (!string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var info = new FileInfo(filePath);
        if (info.Length < 1024 * 1024)
        {
            return null;
        }

        var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new ImageTransferDescriptor(safeFileName, "image/jpeg", stream);
    }
}
