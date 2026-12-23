// Which serial port is owned by which dongle (process wide), so that two dongles can never open the same port.
//
// A dongle claims a port when its selector picks it; the claim stays until the same dongle selects again (its next connect
// attempt), which makes it the new owner of whatever it finds then. An unplugged dongle thus keeps shadowing its old port
// name from the automatic selection of other dongles - the safe direction.

namespace BleSnifferStudio.Link;

/// <summary>
/// Thread safe table of port claims.
/// </summary>
public sealed class PortClaims
{
    private readonly object _lock = new();
    private readonly Dictionary<string, string> _portByDongle = new(StringComparer.Ordinal);

    /// <summary>
    /// Records that <paramref name="dongleId"/> now owns <paramref name="port"/> (replacing its earlier claim).
    /// </summary>
    public void Claim(string dongleId, string port)
    {
        lock (_lock)
        {
            _portByDongle[dongleId] = port;
        }
    }

    /// <summary>
    /// Forgets the claim of a dongle.
    /// </summary>
    public void Release(string dongleId)
    {
        lock (_lock)
        {
            _portByDongle.Remove(dongleId);
        }
    }

    /// <summary>
    /// The dongle that owns <paramref name="port"/>, or null.
    /// </summary>
    public string? OwnerOf(string port)
    {
        lock (_lock)
        {
            return _portByDongle.Where(p => string.Equals(p.Value, port, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).FirstOrDefault();
        }
    }

    /// <summary>
    /// True when a dongle other than <paramref name="dongleId"/> owns <paramref name="port"/>.
    /// </summary>
    public bool IsClaimedByOther(string port, string dongleId)
    {
        lock (_lock)
        {
            return _portByDongle.Any(p => p.Key != dongleId && string.Equals(p.Value, port, StringComparison.OrdinalIgnoreCase));
        }
    }
}
