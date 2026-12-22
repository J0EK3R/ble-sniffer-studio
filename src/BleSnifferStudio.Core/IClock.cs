// Time source abstraction: every component that needs "now" takes an IClock so tests can control time.

namespace BleSnifferStudio;

/// <summary>
/// Source of the current time.
/// </summary>
public interface IClock
{
    /// <summary>
    /// Current UTC time in microseconds since the Unix epoch.
    /// </summary>
    long NowUs();
}

/// <summary>
/// The system clock.
/// </summary>
public sealed class SystemClock : IClock
{
    /// <summary>
    /// Shared instance.
    /// </summary>
    public static readonly SystemClock Instance = new();

    /// <inheritdoc />
    public long NowUs() => (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10;
}
