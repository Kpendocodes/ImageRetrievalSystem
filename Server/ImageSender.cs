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

    public async Task SendImageAsync(Stream imageStream, string imageName, string contentType, ClientConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imageStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(imageName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(connection);

        connection.StateMachine.EnsureState(ClientState.Ready);
        var startResult = connection.StateMachine.HandleCommand(ServerCommand.StartImageTransfer);
        if (!startResult.Success)
        {
            throw new InvalidOperationException(startResult.Message);
        }

        try
        {
            var imageLength = imageStream.CanSeek ? imageStream.Length : -1;
            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.ImageStart,
                    connection.Token,
                    _packetHandler.SerializePayload(new ImageStartPacket(imageName, imageLength, contentType, _chunkSize)),
                    sequenceNumber: 0),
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
                var isLastChunk = imageStream.CanSeek && imageStream.Position >= imageStream.Length;
                await _packetHandler.SendAsync(
                    connection.Stream,
                    new PacketEnvelope(
                        PacketType.ImageChunk,
                        connection.Token,
                        _packetHandler.SerializePayload(new ImageChunkPacket(imageName, chunkIndex, data)),
                        flags: isLastChunk ? PacketFlags.LastChunk : PacketFlags.None,
                        sequenceNumber: (uint)chunkIndex),
                    cancellationToken);

                chunkIndex++;
            }

            await _packetHandler.SendAsync(
                connection.Stream,
                new PacketEnvelope(
                    PacketType.ImageComplete,
                    connection.Token,
                    _packetHandler.SerializePayload(new { imageName }),
                    sequenceNumber: (uint)chunkIndex),
                cancellationToken);
        }
        finally
        {
            connection.StateMachine.HandleCommand(ServerCommand.CompleteImageTransfer);
        }
    }
}
