using System;
using System.IO;

namespace ImageRetrievalSystem.Server;

public sealed class Logger
{
    private readonly object _sync = new();
    private readonly TextWriter _writer;

    public Logger(TextWriter? writer = null)
    {
        _writer = writer ?? Console.Out;
    }

    public void Debug(string message) => Write("DEBUG", message);

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var content = exception is null
            ? message
            : $"{message}{Environment.NewLine}{exception}";

        Write("ERROR", content);
    }

    private void Write(string level, string message)
    {
        lock (_sync)
        {
            _writer.WriteLine($"[{DateTimeOffset.UtcNow:O}] [{level}] {message}");
            _writer.Flush();
        }
    }
}
