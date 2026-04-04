using ImageRetrievalSystem.Server;

namespace Server.Tests;

public sealed class PacketAuditLoggerTests
{
    [Fact]
    public void Log_WritesJsonLineToFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "irs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var logFile = Path.Combine(tempDir, "packets.log");

        try
        {
            var logger = new PacketAuditLogger("Server", logFile);
            var packetHandler = new PacketHandler();
            var payload = packetHandler.SerializePayload(new { ping = true });
            var envelope = new PacketEnvelope(PacketType.Ping, null, payload, sequenceNumber: 7);

            logger.Log(new PacketWireEvent(
                DateTimeOffset.UtcNow,
                PacketDirection.Tx,
                envelope,
                16,
                "127.0.0.1:5000"));

            Assert.True(File.Exists(logFile));
            var lines = File.ReadAllLines(logFile);
            Assert.Single(lines);
            Assert.Contains("\"PacketType\":\"Ping\"", lines[0], StringComparison.Ordinal);
            Assert.Contains("\"Direction\":\"Tx\"", lines[0], StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
