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
    public const byte CurrentProtocolVersion = 1;

    private const int HeaderLength = 1 + 2 + 2 + 4 + 4;
    private const int ChecksumLength = 4;
    private const int MaxPayloadLength = 32 * 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public event Action<PacketWireEvent>? PacketObserved;

    public async Task SendAsync(NetworkStream stream, PacketEnvelope packet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(packet);

        var payload = SerializePayloadEnvelope(packet);
        if (payload.Length > MaxPayloadLength)
        {
            throw new InvalidDataException($"Payload too large: {payload.Length} bytes.");
        }

        var header = BuildHeader(packet.Version, packet.Type, packet.Flags, payload.Length, packet.SequenceNumber);
        var checksum = ComputeChecksum(header, payload);
        var checksumBytes = new byte[ChecksumLength];
        BinaryPrimitives.WriteUInt32BigEndian(checksumBytes, checksum);

        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.WriteAsync(checksumBytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);

        PacketObserved?.Invoke(new PacketWireEvent(
            DateTimeOffset.UtcNow,
            PacketDirection.Tx,
            packet,
            payload.Length,
            TryResolveRemoteEndpoint(stream)));
    }

    public async Task<PacketEnvelope?> ReceiveAsync(NetworkStream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = new byte[HeaderLength];
        var headerBytesRead = await ReadExactAsync(stream, header, cancellationToken);
        if (headerBytesRead == 0)
        {
            return null;
        }

        var version = header[0];
        if (version != CurrentProtocolVersion)
        {
            throw new InvalidDataException($"Unsupported protocol version: {version}. Expected: {CurrentProtocolVersion}.");
        }

        var type = (PacketType)BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1, 2));
        var flags = (PacketFlags)BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3, 2));
        var payloadLength = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(5, 4));
        var sequenceNumber = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(9, 4));

        if (payloadLength > MaxPayloadLength)
        {
            throw new InvalidDataException($"Payload too large: {payloadLength} bytes.");
        }

        var payload = new byte[payloadLength];
        if (payloadLength > 0)
        {
            await ReadExactAsync(stream, payload, cancellationToken);
        }

        var checksumBytes = new byte[ChecksumLength];
        await ReadExactAsync(stream, checksumBytes, cancellationToken);
        var expectedChecksum = BinaryPrimitives.ReadUInt32BigEndian(checksumBytes);
        var actualChecksum = ComputeChecksum(header, payload);
        if (expectedChecksum != actualChecksum)
        {
            throw new InvalidDataException(
                $"Checksum validation failed. Expected: 0x{expectedChecksum:X8}, Actual: 0x{actualChecksum:X8}.");
        }

        var payloadEnvelope = DeserializePayloadEnvelope(payload);
        var receivedPacket = new PacketEnvelope(
            type,
            payloadEnvelope.Token,
            payloadEnvelope.Payload,
            payloadEnvelope.CorrelationId,
            payloadEnvelope.TimestampUtc,
            flags,
            sequenceNumber,
            version);

        PacketObserved?.Invoke(new PacketWireEvent(
            DateTimeOffset.UtcNow,
            PacketDirection.Rx,
            receivedPacket,
            payload.Length,
            TryResolveRemoteEndpoint(stream)));

        return receivedPacket;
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

    private static byte[] BuildHeader(
        byte version,
        PacketType packetType,
        PacketFlags flags,
        int payloadLength,
        uint sequenceNumber)
    {
        var header = new byte[HeaderLength];
        header[0] = version;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(1, 2), (ushort)packetType);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(3, 2), (ushort)flags);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(5, 4), (uint)payloadLength);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(9, 4), sequenceNumber);
        return header;
    }

    private static uint ComputeChecksum(byte[] header, byte[] payload)
    {
        var checksum = 2166136261u;
        checksum = AccumulateChecksum(checksum, header);
        checksum = AccumulateChecksum(checksum, payload);
        return checksum;
    }

    private static uint AccumulateChecksum(uint seed, byte[] data)
    {
        unchecked
        {
            var checksum = seed;
            foreach (var b in data)
            {
                checksum ^= b;
                checksum *= 16777619;
            }

            return checksum;
        }
    }

    private static byte[] SerializePayloadEnvelope(PacketEnvelope packet)
    {
        var payloadEnvelope = new PayloadEnvelope(
            packet.Token,
            packet.Payload,
            packet.CorrelationId,
            packet.TimestampUtc);

        return JsonSerializer.SerializeToUtf8Bytes(payloadEnvelope, SerializerOptions);
    }

    private static PayloadEnvelope DeserializePayloadEnvelope(byte[] payload)
    {
        if (payload.Length == 0)
        {
            return new PayloadEnvelope(null, default, null, DateTimeOffset.UtcNow);
        }

        var parsed = JsonSerializer.Deserialize<PayloadEnvelope>(payload, SerializerOptions)
            ?? throw new InvalidDataException("Payload envelope is invalid.");

        return parsed with
        {
            Payload = parsed.Payload.ValueKind is JsonValueKind.Undefined ? default : parsed.Payload.Clone()
        };
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var totalBytesRead = 0;

        while (totalBytesRead < buffer.Length)
        {
            var bytesRead = await stream.ReadAsync(
                buffer.AsMemory(totalBytesRead, buffer.Length - totalBytesRead),
                cancellationToken);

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

    private static string? TryResolveRemoteEndpoint(NetworkStream stream)
    {
        try
        {
            return stream.Socket.RemoteEndPoint?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private sealed record PayloadEnvelope(
        string? Token,
        JsonElement Payload,
        string? CorrelationId,
        DateTimeOffset TimestampUtc);
}

public enum PacketDirection
{
    Tx,
    Rx
}

public sealed record PacketWireEvent(
    DateTimeOffset TimestampUtc,
    PacketDirection Direction,
    PacketEnvelope Packet,
    int PayloadLength,
    string? RemoteEndpoint);

public enum PacketType : ushort
{
    AuthRequest = 1,
    AuthResponse = 2,
    SetStateRequest = 3,
    SetStateResponse = 4,
    RequestImage = 5,
    Ping = 6,
    ImageStart = 7,
    ImageChunk = 8,
    ImageComplete = 9,
    Error = 10
}

[Flags]
public enum PacketFlags : ushort
{
    None = 0,
    LastChunk = 1
}

public sealed record PacketEnvelope
{
    public PacketEnvelope(
        PacketType type,
        string? token,
        JsonElement payload,
        string? correlationId = null,
        DateTimeOffset? timestampUtc = null,
        PacketFlags flags = PacketFlags.None,
        uint sequenceNumber = 0,
        byte version = PacketHandler.CurrentProtocolVersion)
    {
        Type = type;
        Token = token;
        Payload = payload;
        CorrelationId = correlationId;
        TimestampUtc = timestampUtc ?? DateTimeOffset.UtcNow;
        Flags = flags;
        SequenceNumber = sequenceNumber;
        Version = version;
    }

    public byte Version { get; init; }

    public PacketType Type { get; init; }

    public PacketFlags Flags { get; init; }

    public uint SequenceNumber { get; init; }

    public string? Token { get; init; }

    public JsonElement Payload { get; init; }

    public string? CorrelationId { get; init; }

    public DateTimeOffset TimestampUtc { get; init; }
}

public sealed record AuthRequest(string Username, string Password);

public sealed record AuthResponse(bool Success, string Message, string? Token);

public sealed record SetStateRequest(string TargetState);

public sealed record SetStateResponse(bool Success, string Message, string CurrentState);

public sealed record ImageRequestPacket(string ImageName);

public sealed record ImageStartPacket(string ImageName, long Length, string ContentType, int ChunkSize);

public sealed record ImageChunkPacket(string ImageName, int Index, string Data);

public sealed record ErrorPacket(string Message);
