using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ImageRetrievalSystem.Server;

public sealed class ImageSender
{
    private readonly PacketHandler _packetHandler;
    private readonly int _chunkSize;

    public ImageSender(PacketHandler packetHandler, int chunkSize = 64 * 1024)
    {
        _packetHandler = packetHandler ?? throw new ArgumentNullException(nameof(packetHandler));
        _chunkSize = chunkSize > 0 ? chunkSize : throw new ArgumentOutOfRangeException(nameof(chunkSize));
    }

    public Task SendImageAsync(
        Stream imageStream,
        string imageName,
        string contentType,
        ClientConnection connection,
        CancellationToken cancellationToken = default)
    {
        return SendImageAsync(imageStream, imageName, contentType, connection, correlationId: null, cancellationToken);
    }

    public async Task SendImageAsync(
        Stream imageStream,
        string imageName,
        string contentType,
        ClientConnection connection,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(imageName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(connection);

        connection.StateMachine.EnsureState(ClientState.Authenticated, ClientState.SendingImage);
        connection.StateMachine.TransitionTo(ClientState.SendingImage);

        try
        {
            var imageLength = imageStream.CanSeek ? imageStream.Length : -1;
            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.ImageStart,
                    connection.Token,
                    _packetHandler.SerializePayload(new ImageStartPacket(imageName, imageLength, contentType, _chunkSize)),
                    correlationId),
                cancellationToken);

            var buffer = new byte[_chunkSize];
            var chunkIndex = 0;

            while (true)
            {
                var bytesRead = await imageStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (bytesRead == 0)
                {
                    break;
                }

                var data = Convert.ToBase64String(buffer, 0, bytesRead);
                await _packetHandler.SendAsync(
                    connection.Stream,
                    new PacketEnvelope(
                        PacketType.ImageChunk,
                        connection.Token,
                        _packetHandler.SerializePayload(new ImageChunkPacket(imageName, chunkIndex++, data)),
                        correlationId),
                    cancellationToken);
            }

            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.ImageComplete,
                    connection.Token,
                    _packetHandler.SerializePayload(new { imageName }),
                    correlationId),
                cancellationToken);
        }
        finally
        {
            connection.StateMachine.TransitionTo(ClientState.Authenticated);
        }
    }
}
