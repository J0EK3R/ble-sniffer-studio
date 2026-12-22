// Feeds log lines into the in-memory log shown on the status page.

using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Logger provider writing into an <see cref="ActivityLog"/>.
/// </summary>
public sealed class ActivityLogProvider(ActivityLog log) : ILoggerProvider
{
    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new Sink(log, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private static string Short(LogLevel level) => level switch
    {
        LogLevel.Information => "INFO", LogLevel.Warning => "WARN", _ => level.ToString().ToUpperInvariant(),
    };

    private sealed class Sink(ActivityLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            log.AddLine($"{DateTime.Now:HH:mm:ss} {Short(logLevel)} {category}: {formatter(state, exception)}");
    }
}
