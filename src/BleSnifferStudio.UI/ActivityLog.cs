// Small in-memory rings with the latest MCP calls and log lines for the status page.

using BleSnifferStudio.Mcp;

namespace BleSnifferStudio.UI;

/// <summary>
/// Thread safe bounded history of MCP calls and log lines.
/// </summary>
public sealed class ActivityLog
{
    private const int CallCapacity = 100;
    private const int LineCapacity = 500;

    private readonly object _lock = new();
    private readonly LinkedList<ToolCallRecord> _calls = new();
    private readonly LinkedList<string> _lines = new();

    /// <summary>
    /// Remembers a finished tool call.
    /// </summary>
    public void AddCall(ToolCallRecord call) => Add(_calls, call, CallCapacity);

    /// <summary>
    /// Remembers a log line.
    /// </summary>
    public void AddLine(string line) => Add(_lines, line, LineCapacity);

    /// <summary>
    /// Latest MCP calls, newest first.
    /// </summary>
    public IReadOnlyList<ToolCallRecord> Calls()
    {
        lock (_lock)
        {
            return _calls.Reverse().ToList();
        }
    }

    /// <summary>
    /// Latest log lines, newest first.
    /// </summary>
    public IReadOnlyList<string> Lines()
    {
        lock (_lock)
        {
            return _lines.Reverse().ToList();
        }
    }

    private void Add<T>(LinkedList<T> list, T item, int capacity)
    {
        lock (_lock)
        {
            list.AddLast(item);
            while (list.Count > capacity)
            {
                list.RemoveFirst();
            }
        }
    }
}
