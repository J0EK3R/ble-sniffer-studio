// Minimal rotating file logger (1 MB x 5 files) so the host needs no third-party logging package.

using System.Text;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Writes log lines to a file and rotates it (<c>file.1</c> ... <c>file.5</c>) when it exceeds the size limit.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const long MaxBytes = 1_000_000;
    private const int Backups = 5;

    private readonly string _path;
    private readonly object _lock = new();
    private StreamWriter _writer;

    /// <summary>
    /// Opens (appends to) the log file; creates the directory if needed.
    /// </summary>
    /// <param name="path">Log file path.</param>
    public FileLoggerProvider(string path)
    {
        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _writer = Open();
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _writer.Dispose();
        }
    }

    private StreamWriter Open() => new(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
    {
        AutoFlush = true,
    };

    // Appends one line; rotates first if the file is full. A failing disk must never throw into the caller (it may be
    // the serial reader thread): the line is lost.
    private void Write(string line)
    {
        lock (_lock)
        {
            try
            {
                if (_writer.BaseStream.Length > MaxBytes)
                {
                    Rotate();
                }

                _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // nothing sensible left to do for a logger that cannot write
            }
        }
    }

    // Shifts file.N -> file.N+1 and starts a fresh file.
    private void Rotate()
    {
        _writer.Dispose();
        for (var i = Backups - 1; i >= 1; i--)
        {
            if (File.Exists($"{_path}.{i}"))
            {
                File.Move($"{_path}.{i}", $"{_path}.{i + 1}", true);
            }
        }

        File.Move(_path, $"{_path}.1", true);
        _writer = Open();
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {logLevel.ToString().ToUpperInvariant()} {category}: {formatter(state, exception)}";
            owner.Write(exception is null ? text : text + Environment.NewLine + exception);
        }
    }
}
