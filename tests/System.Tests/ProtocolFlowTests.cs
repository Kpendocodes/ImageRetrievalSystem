using System.Net;
using System.Net.Sockets;
using ImageRetrievalSystem.Server;
using TCPServer = ImageRetrievalSystem.Server.TCPListener;

namespace System.Tests;

public sealed class ProtocolFlowTests
{
    [Fact]
    public async Task EndToEnd_LoginSetReadyRequestImage_CompletesLargeTransfer()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "irs-system-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var imagePath = Path.Combine(tempDir, "sample_large.jpg");

        await File.WriteAllBytesAsync(imagePath, BuildPseudoJpeg(1024 * 1024 + 4096));

        var serverPacketHandler = new PacketHandler();
        var server = new TCPServer(
            new IPEndPoint(IPAddress.Loopback, 0),
            serverPacketHandler,
            new Authenticator(("demo", "demo123")),
            new Logger(TextWriter.Null));

        server.ImageRequested += (_, request, _) =>
        {
            if (!string.IsNullOrWhiteSpace(request.ImageName) &&
                !string.Equals(request.ImageName, Path.GetFileName(imagePath), StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(ImageLookupResult.NotFound($"Image not found: {request.ImageName}"));
            }

            return Task.FromResult(ImageLookupResult.Found(imagePath, "image/jpeg"));
        };

        using var cts = new CancellationTokenSource();
        var serverTask = server.StartAsync(cts.Token);

        try
        {
            var endpoint = await WaitForEndpointAsync(server, TimeSpan.FromSeconds(5));
            using var client = new TcpClient();
            await client.ConnectAsync(endpoint.Address, endpoint.Port, cts.Token);
            await using var stream = client.GetStream();

            var clientHandler = new PacketHandler();

            var authResponse = await ExchangeAsync(
                clientHandler,
                stream,
                new PacketEnvelope(
                    PacketType.AuthRequest,
                    null,
                    clientHandler.SerializePayload(new AuthRequest("demo", "demo123")),
                    correlationId: "auth-1"),
                cts.Token);

            Assert.Equal(PacketType.AuthResponse, authResponse.Type);
            var authPayload = clientHandler.DeserializePayload<AuthResponse>(authResponse);
            Assert.NotNull(authPayload);
            Assert.True(authPayload!.Success);
            Assert.False(string.IsNullOrWhiteSpace(authPayload.Token));

            var token = authPayload.Token!;

            var stateResponse = await ExchangeAsync(
                clientHandler,
                stream,
                new PacketEnvelope(
                    PacketType.SetStateRequest,
                    token,
                    clientHandler.SerializePayload(new SetStateRequest("READY")),
                    correlationId: "state-1"),
                cts.Token);

            Assert.Equal(PacketType.SetStateResponse, stateResponse.Type);
            var statePayload = clientHandler.DeserializePayload<SetStateResponse>(stateResponse);
            Assert.NotNull(statePayload);
            Assert.True(statePayload!.Success);
            Assert.Equal("READY", statePayload.CurrentState);

            await clientHandler.SendAsync(
                stream,
                new PacketEnvelope(
                    PacketType.RequestImage,
                    token,
                    clientHandler.SerializePayload(new ImageRequestPacket(Path.GetFileName(imagePath))),
                    correlationId: "img-1"),
                cts.Token);

            var startPacket = await ReceiveRequiredAsync(clientHandler, stream, cts.Token);
            Assert.Equal(PacketType.ImageStart, startPacket.Type);
            var startPayload = clientHandler.DeserializePayload<ImageStartPacket>(startPacket);
            Assert.NotNull(startPayload);
            Assert.True(startPayload!.Length >= 1024 * 1024);

            var output = new MemoryStream();
            var expectedSequence = 0u;
            var sawLastChunk = false;

            while (true)
            {
                var packet = await ReceiveRequiredAsync(clientHandler, stream, cts.Token);
                if (packet.Type == PacketType.ImageChunk)
                {
                    Assert.Equal(expectedSequence, packet.SequenceNumber);
                    if (packet.Flags.HasFlag(PacketFlags.LastChunk))
                    {
                        sawLastChunk = true;
                    }

                    var chunk = clientHandler.DeserializePayload<ImageChunkPacket>(packet);
                    Assert.NotNull(chunk);
                    var bytes = Convert.FromBase64String(chunk!.Data);
                    await output.WriteAsync(bytes, cts.Token);
                    expectedSequence++;
                    continue;
                }

                Assert.Equal(PacketType.ImageComplete, packet.Type);
                break;
            }

            Assert.True(sawLastChunk);
            Assert.Equal(startPayload.Length, output.Length);
            Assert.True(output.Length >= 1024 * 1024);
        }
        finally
        {
            cts.Cancel();
            try
            {
                await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }

            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    private static async Task<PacketEnvelope> ExchangeAsync(
        PacketHandler handler,
        NetworkStream stream,
        PacketEnvelope request,
        CancellationToken cancellationToken)
    {
        await handler.SendAsync(stream, request, cancellationToken);
        return await ReceiveRequiredAsync(handler, stream, cancellationToken);
    }

    private static async Task<PacketEnvelope> ReceiveRequiredAsync(
        PacketHandler handler,
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var packet = await handler.ReceiveAsync(stream, cancellationToken);
        Assert.NotNull(packet);
        return packet!;
    }

    private static async Task<IPEndPoint> WaitForEndpointAsync(TCPServer server, TimeSpan timeout)
    {
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < timeout)
        {
            if (server.LocalEndpoint is IPEndPoint endpoint && endpoint.Port > 0)
            {
                return endpoint;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("Server failed to bind to a local endpoint in time.");
    }

    private static byte[] BuildPseudoJpeg(int totalBytes)
    {
        if (totalBytes < 4)
        {
            throw new ArgumentOutOfRangeException(nameof(totalBytes));
        }

        var bytes = new byte[totalBytes];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[^2] = 0xFF;
        bytes[^1] = 0xD9;
        Random.Shared.NextBytes(bytes.AsSpan(2, totalBytes - 4));
        return bytes;
    }
}
