// Polling helpers: tests wait for conditions instead of sleeping for fixed times.

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Waits for conditions with a deadline.
/// </summary>
public static class Polling
{
    /// <summary>
    /// Polls <paramref name="condition"/> every few milliseconds until it holds or the timeout expires.
    /// </summary>
    /// <returns>The final value of the condition.</returns>
    public static async Task<bool> UntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(5);
        }

        return condition();
    }
}
