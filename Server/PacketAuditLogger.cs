using System.Text;
using System.Text.Json;

namespace ImageRetrievalSystem.Server;

public sealed class PacketAuditLogger : IDisposable
{
    private readonly object _sync = new();
    private readonly StreamWriter _writer;

    public PacketAuditLogger(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _writer = new StreamWriter(new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
    }

    public void Log(string owner, string direction, PacketEnvelope packet, byte[] serializedBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(direction);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(serializedBytes);

        var entry = new PacketAuditEntry(
            DateTimeOffset.UtcNow,
            owner,
            direction.ToUpperInvariant(),
            packet.Type.ToString(),
            packet.CorrelationId,
            serializedBytes.Length,
            Encoding.UTF8.GetString(serializedBytes));

        var line = JsonSerializer.Serialize(entry);

        lock (_sync)
        {
            _writer.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _writer.Dispose();
        }
    }
}

public sealed record PacketAuditEntry(
    DateTimeOffset LoggedAtUtc,
    string Owner,
    string Direction,
    string PacketType,
    string? CorrelationId,
    int PacketLengthBytes,
    string PacketJson);
