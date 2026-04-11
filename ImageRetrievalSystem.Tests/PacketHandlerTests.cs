using System.Net;
using System.Net.Sockets;
using ImageRetrievalSystem.Server;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class PacketHandlerTests
{

    [Fact]
    public async Task ReceiveAsync_WhenConnectionClosedBeforeHeader_ReturnsNull()
    {
        var handler = new PacketHandler();
        await using var pair = await TestSocketHelper.CreateConnectedPairAsync();

        pair.Client.Dispose();

        var packet = await handler.ReceiveAsync(pair.ServerStream);

        Assert.Null(packet);
    }

    [Fact]
    public void SerializePayload_AndDeserializePayload_WorkForSearchRequest()
    {
        var handler = new PacketHandler();
        var packet = new PacketEnvelope(
            PacketType.SearchRequest,
            "abc",
            handler.SerializePayload(new SearchRequest("cats", 5)));

        var payload = handler.DeserializePayload<SearchRequest>(packet);

        Assert.NotNull(payload);
        Assert.Equal("cats", payload!.Query);
        Assert.Equal(5, payload.MaxResults);
    }

    [Fact]
    public async Task ReceiveAsync_WithZeroLengthHeader_ThrowsInvalidDataException()
    {
        var handler = new PacketHandler();
        await using var pair = await TestSocketHelper.CreateConnectedPairAsync();

        var zeroHeader = new byte[4]; // all zeros = length 0
        await pair.ClientStream.WriteAsync(zeroHeader);
        await pair.ClientStream.FlushAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => handler.ReceiveAsync(pair.ServerStream));
    }
}
