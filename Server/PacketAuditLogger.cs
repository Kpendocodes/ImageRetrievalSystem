using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImageRetrievalSystem.Server;

public sealed class PacketAuditLogger
{
    private readonly object _sync = new();
    private readonly string _applicationName;
    private readonly string _filePath;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public PacketAuditLogger(string applicationName, string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        _applicationName = applicationName.Trim();
        _filePath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public void Log(PacketWireEvent packetEvent)
    {
        var entry = new PacketAuditLogEntry(
            TimestampUtc: packetEvent.TimestampUtc,
            Application: _applicationName,
            Direction: packetEvent.Direction.ToString(),
            Endpoint: packetEvent.RemoteEndpoint,
            PacketType: packetEvent.Packet.Type.ToString(),
            Version: packetEvent.Packet.Version,
            Flags: packetEvent.Packet.Flags.ToString(),
            SequenceNumber: packetEvent.Packet.SequenceNumber,
            PayloadLength: packetEvent.PayloadLength,
            TokenPresent: !string.IsNullOrWhiteSpace(packetEvent.Packet.Token),
            CorrelationId: packetEvent.Packet.CorrelationId);

        var line = JsonSerializer.Serialize(entry, SerializerOptions);
        lock (_sync)
        {
            File.AppendAllText(_filePath, line + Environment.NewLine);
        }
    }
}

public sealed record PacketAuditLogEntry(
    DateTimeOffset TimestampUtc,
    string Application,
    string Direction,
    string? Endpoint,
    string PacketType,
    byte Version,
    string Flags,
    uint SequenceNumber,
    int PayloadLength,
    bool TokenPresent,
    string? CorrelationId);
