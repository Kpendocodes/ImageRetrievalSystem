using System.IO;
using ImageRetrievalSystem.Server;
using Xunit;

namespace ImageRetrievalSystem.Tests;

public class LoggerTests
{
    [Fact]
    public void Info_WritesInfoLevelAndMessage()
    {
        using var writer = new StringWriter();
        var logger = new Logger(writer);

        logger.Info("Server started");

        var text = writer.ToString();
        Assert.Contains("[INFO]", text);
        Assert.Contains("Server started", text);
    }

    [Fact]
    public void Debug_WritesDebugLevel()
    {
        using var writer = new StringWriter();
        var logger = new Logger(writer);

        logger.Debug("Debug message");

        var text = writer.ToString();
        Assert.Contains("[DEBUG]", text);
        Assert.Contains("Debug message", text);
    }

    [Fact]
    public void Warn_WritesWarnLevel()
    {
        using var writer = new StringWriter();
        var logger = new Logger(writer);

        logger.Warn("Warning message");

        var text = writer.ToString();
        Assert.Contains("[WARN]", text);
        Assert.Contains("Warning message", text);
    }

    [Fact]
    public void Error_WithException_WritesBothMessageAndException()
    {
        using var writer = new StringWriter();
        var logger = new Logger(writer);
        var ex = new InvalidOperationException("Boom");

        logger.Error("Something failed", ex);

        var text = writer.ToString();
        Assert.Contains("[ERROR]", text);
        Assert.Contains("Something failed", text);
        Assert.Contains("Boom", text);
    }

    [Fact]
    public void Error_WithoutException_WritesMessage()
    {
        using var writer = new StringWriter();
        var logger = new Logger(writer);

        logger.Error("Plain error");

        var text = writer.ToString();
        Assert.Contains("[ERROR]", text);
        Assert.Contains("Plain error", text);
    }
}
