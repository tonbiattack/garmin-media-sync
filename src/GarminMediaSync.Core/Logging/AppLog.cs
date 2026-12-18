using System.Text;

namespace GarminMediaSync.Core.Logging;

/// <summary>Minimal daily-rolling text log. Logging never throws into the caller.</summary>
public sealed class AppLog
{
    private readonly object gate = new();
    private readonly string directory;

    public AppLog(string? directory = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GarminMediaSync", "logs")
            : directory;
        this.directory = baseDir;
    }

    public string LogFilePath => Path.Combine(directory, $"log-{DateTime.Now:yyyyMMdd}.txt");

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var line = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"))
                .Append(" [").Append(level).Append("] ")
                .Append(message);
            if (exception is not null)
            {
                line.AppendLine().Append(exception);
            }
            lock (gate)
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Logging is best-effort.
        }
    }
}
