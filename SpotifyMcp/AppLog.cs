using Microsoft.Extensions.Logging;

namespace SpotifyMcp;

/// <summary>
/// Writes everything to logs\spotifymcp-YYYY-MM-DD.log (next to the publish folder by default)
/// and to stderr. Never writes to stdout, which belongs to the MCP protocol.
/// Override the folder with the SPOTIFYMCP_LOG_DIR environment variable.
/// </summary>
public static class AppLog
{
    static readonly object Gate = new();
    public static string Dir { get; private set; } = "";

    public static void Init(string? configuredDir)
    {
        Dir = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredDir)
            ? Path.Combine(AppContext.BaseDirectory, "..", "logs")
            : configuredDir);
        Directory.CreateDirectory(Dir);
    }

    static string FilePath => Path.Combine(Dir, $"spotifymcp-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    public static void Write(string level, string message, Exception? ex = null)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        if (ex is not null) line += Environment.NewLine + ex;
        lock (Gate)
        {
            try { if (Dir.Length > 0) File.AppendAllText(FilePath, line + Environment.NewLine); } catch { /* never crash on logging */ }
        }
        try { Console.Error.WriteLine(line); } catch { }
    }
}

/// <summary>Routes Microsoft.Extensions.Logging (host + MCP SDK logs) into AppLog.</summary>
public sealed class AppLogProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(categoryName);
    public void Dispose() { }

    sealed class Logger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            AppLog.Write(level.ToString().ToUpperInvariant(), $"{category}: {formatter(state, exception)}", exception);
        }
    }
}
