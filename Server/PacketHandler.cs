using System;
using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ImageRetrievalSystem.Server;

public sealed class PacketHandler
{
    private readonly PacketAuditLogger? _packetAuditLogger;
    private readonly string _auditOwner;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public PacketHandler(PacketAuditLogger? packetAuditLogger = null, string auditOwner = "app")
    {
        _packetAuditLogger = packetAuditLogger;
        _auditOwner = string.IsNullOrWhiteSpace(auditOwner) ? "app" : auditOwner.Trim();
    }

    public async Task SendAsync(NetworkStream stream, PacketEnvelope packet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(packet);

        var payload = JsonSerializer.SerializeToUtf8Bytes(packet, SerializerOptions);
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);

        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);

        _packetAuditLogger?.Log(_auditOwner, "TX", packet, payload);
    }

    public async Task<PacketEnvelope?> ReceiveAsync(NetworkStream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = new byte[sizeof(int)];
        var headerBytesRead = await ReadExactAsync(stream, header, cancellationToken);
        if (headerBytesRead == 0)
        {
            return null;
        }

        var payloadLength = BinaryPrimitives.ReadInt32BigEndian(header);
        if (payloadLength <= 0)
        {
            throw new InvalidDataException("Packet length must be greater than zero.");
        }

        var payload = new byte[payloadLength];
        await ReadExactAsync(stream, payload, cancellationToken);
        var packet = JsonSerializer.Deserialize<PacketEnvelope>(payload, SerializerOptions);
        if (packet is not null)
        {
            _packetAuditLogger?.Log(_auditOwner, "RX", packet, payload);
        }

        return packet;
    }

    public JsonElement SerializePayload<T>(T payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, SerializerOptions);
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    public T? DeserializePayload<T>(PacketEnvelope packet)
    {
        return packet.Payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            ? default
            : packet.Payload.Deserialize<T>(SerializerOptions);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var totalBytesRead = 0;

        while (totalBytesRead < buffer.Length)
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(totalBytesRead, buffer.Length - totalBytesRead), cancellationToken);
            if (bytesRead == 0)
            {
                if (totalBytesRead == 0)
                {
                    return 0;
                }

                throw new EndOfStreamException("Connection closed before the packet was fully read.");
            }

            totalBytesRead += bytesRead;
        }

        return totalBytesRead;
    }
}

public enum PacketType
{
    AuthRequest,
    AuthResponse,
    StateCommandRequest,
    StateCommandResponse,
    Ping,
    SearchRequest,
    SearchResponse,
    ImageRequest,
    ImageStart,
    ImageChunk,
    ImageComplete,
    Error
}

public sealed record PacketEnvelope
{
    public PacketEnvelope(
        PacketType type,
        string? token,
        JsonElement payload,
        string? correlationId = null,
        DateTimeOffset timestampUtc = default)
    {
        Type = type;
        Token = token;
        Payload = payload;
        CorrelationId = correlationId;
        TimestampUtc = timestampUtc == default ? DateTimeOffset.UtcNow : timestampUtc;
    }

    public PacketType Type { get; init; }

    public string? Token { get; init; }

    public JsonElement Payload { get; init; }

    public string? CorrelationId { get; init; }

    public DateTimeOffset TimestampUtc { get; init; }
}

public sealed record AuthRequest(string Username, string Password);

public sealed record AuthResponse(bool Success, string Message, string? Token);

public sealed record StateCommandRequest(string Command);

public sealed record StateCommandResponse(bool Success, string Message, string CurrentState);

public sealed record SearchRequest(string Query, int MaxResults = 10);

public sealed record SearchResponse(string Query, string[] ImageIds);

public sealed record ImageRequest(string ImageId);

public sealed record ImageStartPacket(string ImageName, long Length, string ContentType, int ChunkSize);

public sealed record ImageChunkPacket(string ImageName, int Index, string Data);

public sealed record ErrorPacket(string Message);
