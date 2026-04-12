using System.Net.Sockets;
using ImageRetrievalSystem.Server;

namespace ImageRetrievalSystem.Client;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var (host, port) = ParseArgs(args);
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var logsDirectory = Path.Combine(repoRoot, "logs");
        var downloadsDirectory = Path.Combine(repoRoot, "downloads");
        var packetLogPath = Path.Combine(logsDirectory, "client-packets.log");

        Directory.CreateDirectory(logsDirectory);
        Directory.CreateDirectory(downloadsDirectory);

        using var packetAuditLogger = new PacketAuditLogger(packetLogPath);

        Console.WriteLine("Image Retrieval Client");
        Console.WriteLine($"Connecting to tcp://{host}:{port} ...");
        Console.WriteLine($"Downloads directory: {downloadsDirectory}");
        Console.WriteLine($"Packet log: {packetLogPath}");

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(host, port);
        using var stream = tcpClient.GetStream();

        Console.WriteLine("Connected.");
        Console.WriteLine("Commands: login <username> <password>, state <activate|sendimage|reset>, search <query>, download <imageName>, ping, quit");

        var packetHandler = new PacketHandler(packetAuditLogger, "client");
        string? authToken = null;

        while (true)
        {
            Console.Write("client> ");
            var input = Console.ReadLine()?.Trim();

            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            if (string.Equals(input, "quit", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(input, "exit", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (input.StartsWith("login ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3)
                {
                    Console.WriteLine("Usage: login <username> <password>");
                    continue;
                }

                var username = parts[1];
                var password = parts[2];

                var response = await SendAndReceiveAsync(
                    packetHandler,
                    stream,
                    new PacketEnvelope(
                        PacketType.AuthRequest,
                        null,
                        packetHandler.SerializePayload(new AuthRequest(username, password)),
                        Guid.NewGuid().ToString("N")));

                if (response is null)
                {
                    Console.WriteLine("Server disconnected.");
                    break;
                }

                if (response.Type == PacketType.AuthResponse)
                {
                    var authResponse = packetHandler.DeserializePayload<AuthResponse>(response);
                    if (authResponse is null)
                    {
                        Console.WriteLine("Invalid auth response.");
                        continue;
                    }

                    if (authResponse.Success)
                    {
                        authToken = authResponse.Token;
                    }

                    Console.WriteLine(authResponse.Message);
                    continue;
                }

                await PrintUnexpectedResponseAsync(packetHandler, response);
                continue;
            }

            if (input.StartsWith("search ", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(authToken))
                {
                    Console.WriteLine("Login first.");
                    continue;
                }

                var query = input["search ".Length..].Trim();
                if (string.IsNullOrWhiteSpace(query))
                {
                    Console.WriteLine("Usage: search <query>");
                    continue;
                }

                var response = await SendAndReceiveAsync(
                    packetHandler,
                    stream,
                    new PacketEnvelope(
                        PacketType.SearchRequest,
                        authToken,
                        packetHandler.SerializePayload(new SearchRequest(query, 20)),
                        Guid.NewGuid().ToString("N")));

                if (response is null)
                {
                    Console.WriteLine("Server disconnected.");
                    break;
                }

                if (response.Type == PacketType.SearchResponse)
                {
                    var searchResponse = packetHandler.DeserializePayload<SearchResponse>(response);
                    if (searchResponse is null)
                    {
                        Console.WriteLine("Invalid search response.");
                        continue;
                    }

                    Console.WriteLine($"Results for \"{searchResponse.Query}\":");
                    if (searchResponse.ImageIds.Length == 0)
                    {
                        Console.WriteLine("- (none)");
                    }
                    else
                    {
                        foreach (var imageId in searchResponse.ImageIds)
                        {
                            Console.WriteLine($"- {imageId}");
                        }
                    }

                    continue;
                }

                await PrintUnexpectedResponseAsync(packetHandler, response);
                continue;
            }

            if (input.StartsWith("state ", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(authToken))
                {
                    Console.WriteLine("Login first.");
                    continue;
                }

                var command = input["state ".Length..].Trim();
                if (string.IsNullOrWhiteSpace(command))
                {
                    Console.WriteLine("Usage: state <activate|sendimage|reset>");
                    continue;
                }

                var response = await SendAndReceiveAsync(
                    packetHandler,
                    stream,
                    new PacketEnvelope(
                        PacketType.StateCommandRequest,
                        authToken,
                        packetHandler.SerializePayload(new StateCommandRequest(command)),
                        Guid.NewGuid().ToString("N")));

                if (response is null)
                {
                    Console.WriteLine("Server disconnected.");
                    break;
                }

                if (response.Type == PacketType.StateCommandResponse)
                {
                    var stateResponse = packetHandler.DeserializePayload<StateCommandResponse>(response);
                    if (stateResponse is null)
                    {
                        Console.WriteLine("Invalid state response.");
                        continue;
                    }

                    Console.WriteLine($"{stateResponse.Message} Current state: {stateResponse.CurrentState}.");
                    continue;
                }

                await PrintUnexpectedResponseAsync(packetHandler, response);
                continue;
            }

            if (input.StartsWith("download ", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(authToken))
                {
                    Console.WriteLine("Login first.");
                    continue;
                }

                var imageName = input["download ".Length..].Trim();
                if (string.IsNullOrWhiteSpace(imageName))
                {
                    Console.WriteLine("Usage: download <imageName>");
                    continue;
                }

                var correlationId = Guid.NewGuid().ToString("N");
                await packetHandler.SendAsync(
                    stream,
                    new PacketEnvelope(
                        PacketType.ImageRequest,
                        authToken,
                        packetHandler.SerializePayload(new ImageRequest(imageName)),
                        correlationId));

                var savedPath = await DownloadImageAsync(packetHandler, stream, correlationId, downloadsDirectory);
                if (savedPath is not null)
                {
                    Console.WriteLine($"Image saved to: {savedPath}");
                }

                continue;
            }

            if (string.Equals(input, "ping", StringComparison.OrdinalIgnoreCase))
            {
                var response = await SendAndReceiveAsync(
                    packetHandler,
                    stream,
                    new PacketEnvelope(
                        PacketType.Ping,
                        authToken,
                        packetHandler.SerializePayload(new { message = "ping" }),
                        Guid.NewGuid().ToString("N")));

                if (response is null)
                {
                    Console.WriteLine("Server disconnected.");
                    break;
                }

                if (response.Type == PacketType.Ping)
                {
                    Console.WriteLine("Pong received.");
                    continue;
                }

                await PrintUnexpectedResponseAsync(packetHandler, response);
                continue;
            }

            Console.WriteLine("Unknown command.");
        }
    }

    private static async Task<PacketEnvelope?> SendAndReceiveAsync(PacketHandler packetHandler, NetworkStream stream, PacketEnvelope request)
    {
        await packetHandler.SendAsync(stream, request);
        return await packetHandler.ReceiveAsync(stream);
    }

    private static Task PrintUnexpectedResponseAsync(PacketHandler packetHandler, PacketEnvelope response)
    {
        if (response.Type == PacketType.Error)
        {
            var error = packetHandler.DeserializePayload<ErrorPacket>(response);
            Console.WriteLine($"Server error: {error?.Message ?? "(unknown)"}");
            return Task.CompletedTask;
        }

        Console.WriteLine($"Unexpected packet type: {response.Type}");
        return Task.CompletedTask;
    }

    private static async Task<string?> DownloadImageAsync(
        PacketHandler packetHandler,
        NetworkStream stream,
        string correlationId,
        string downloadsDirectory)
    {
        FileStream? outputStream = null;
        string? outputPath = null;
        long writtenBytes = 0;

        try
        {
            while (true)
            {
                var packet = await packetHandler.ReceiveAsync(stream);
                if (packet is null)
                {
                    Console.WriteLine("Server disconnected during image transfer.");
                    return null;
                }

                if (packet.Type == PacketType.Error)
                {
                    var error = packetHandler.DeserializePayload<ErrorPacket>(packet);
                    Console.WriteLine($"Server error: {error?.Message ?? "(unknown)"}");
                    return null;
                }

                if (!string.Equals(packet.CorrelationId, correlationId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (packet.Type == PacketType.ImageStart)
                {
                    var start = packetHandler.DeserializePayload<ImageStartPacket>(packet);
                    if (start is null)
                    {
                        Console.WriteLine("Invalid image start packet.");
                        return null;
                    }

                    var safeFileName = Path.GetFileName(start.ImageName);
                    outputPath = BuildUniqueOutputPath(downloadsDirectory, safeFileName);
                    outputStream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

                    Console.WriteLine($"Starting download: {safeFileName} ({start.Length} bytes)");
                    continue;
                }

                if (packet.Type == PacketType.ImageChunk)
                {
                    if (outputStream is null)
                    {
                        Console.WriteLine("Received image chunk before image start.");
                        return null;
                    }

                    var chunk = packetHandler.DeserializePayload<ImageChunkPacket>(packet);
                    if (chunk is null)
                    {
                        Console.WriteLine("Invalid image chunk packet.");
                        return null;
                    }

                    var chunkBytes = Convert.FromBase64String(chunk.Data);
                    await outputStream.WriteAsync(chunkBytes);
                    writtenBytes += chunkBytes.Length;
                    continue;
                }

                if (packet.Type == PacketType.ImageComplete)
                {
                    if (outputStream is null)
                    {
                        Console.WriteLine("Received image complete without image start.");
                        return null;
                    }

                    await outputStream.FlushAsync();
                    Console.WriteLine($"Download complete ({writtenBytes} bytes).");
                    return outputPath;
                }

                Console.WriteLine($"Unexpected packet during image transfer: {packet.Type}");
            }
        }
        finally
        {
            outputStream?.Dispose();
        }
    }

    private static string BuildUniqueOutputPath(string downloadsDirectory, string fileName)
    {
        var safeName = string.IsNullOrWhiteSpace(fileName) ? "download.jpg" : fileName;
        var baseName = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);

        var candidate = Path.Combine(downloadsDirectory, safeName);
        var index = 1;

        while (File.Exists(candidate))
        {
            candidate = Path.Combine(downloadsDirectory, $"{baseName}_{index}{extension}");
            index++;
        }

        return candidate;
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
}
