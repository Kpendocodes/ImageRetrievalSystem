using System.Text;
using ImageRetrievalSystem.Server;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class ImageSenderTests
{
    [Fact]
    public async Task SendImageAsync_WhenStateIsNotAuthenticated_Throws()
    {
        var handler = new PacketHandler();
        var sender = new ImageSender(handler, chunkSize: 1024);

        await using var pair = await TestSocketHelper.CreateConnectedPairAsync();

        var connection = new ClientConnection(
            "conn-3",
            pair.Server,
            pair.ServerStream,
            new StateMachine());

        connection.Token = "token-3";

        using var imageStream = new MemoryStream(new byte[] { 1, 2, 3 });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendImageAsync(imageStream, "bad.jpg", "image/jpeg", connection));
    }

    [Fact]
    public async Task SendImageAsync_SendsDataToStream()
    {
        var handler = new PacketHandler();
        var sender = new ImageSender(handler, chunkSize: 1024);

        await using var pair = await TestSocketHelper.CreateConnectedPairAsync();

        var connection = new ClientConnection(
            "conn-1",
            pair.Server,
            pair.ServerStream,
            new StateMachine());

        connection.Token = "token-1";
        connection.StateMachine.TransitionTo(ClientState.Authenticating);
        connection.StateMachine.TransitionTo(ClientState.Authenticated);

        var bytes = Encoding.UTF8.GetBytes("hello image data");
        using var imageStream = new MemoryStream(bytes);

        await sender.SendImageAsync(imageStream, "test.jpg", "image/jpeg", connection);

        var header = new byte[4];
        var firstRead = await pair.ClientStream.ReadAsync(header, 0, 4);
        Assert.Equal(4, firstRead);

        var payloadLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header);
        Assert.True(payloadLength > 0);

        var payload = new byte[payloadLength];
        var total = 0;
        while (total < payloadLength)
        {
            var read = await pair.ClientStream.ReadAsync(payload, total, payloadLength - total);
            if (read == 0) break;
            total += read;
        }

        Assert.Equal(payloadLength, total);

        var json = Encoding.UTF8.GetString(payload);
        Assert.Contains("image", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendImageAsync_WithTwoChunks_WritesMultiplePacketsToStream()
    {
        var handler = new PacketHandler();
        var sender = new ImageSender(handler, chunkSize: 4);

        await using var pair = await TestSocketHelper.CreateConnectedPairAsync();

        var connection = new ClientConnection(
            "conn-2",
            pair.Server,
            pair.ServerStream,
            new StateMachine());

        connection.Token = "token-2";
        connection.StateMachine.TransitionTo(ClientState.Authenticating);
        connection.StateMachine.TransitionTo(ClientState.Authenticated);

        var bytes = new byte[] { 1, 2, 3, 4, 5, 6, 7 };
        using var imageStream = new MemoryStream(bytes);

        await sender.SendImageAsync(imageStream, "multi.jpg", "image/jpeg", connection);

        long totalBytesRead = 0;
        var buffer = new byte[4096];

        await Task.Delay(100);

        while (pair.Client.Available > 0)
        {
            totalBytesRead += await pair.ClientStream.ReadAsync(buffer, 0, buffer.Length);
        }

        Assert.True(totalBytesRead > 0);
        Assert.Equal(ClientState.Authenticated, connection.StateMachine.CurrentState);
    }
}