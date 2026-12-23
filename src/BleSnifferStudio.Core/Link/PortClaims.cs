// Which serial port is owned by which dongle (process wide), so that two dongles can never open the same port.
//
// A dongle claims a port when its selector picks it. The claim ends when the dongle's link leaves the connected state
// (unplugged, released, failed) and whenever the dongle selects again (a selection starts from a clean slate, so a failing
// selection leaves no claim behind). Without that, two dongles whose ports were swapped by a replug would lock each other out.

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
    /// Claims <paramref name="port"/> for <paramref name="dongleId"/> unless another dongle owns it; check and claim are one atomic step.
    /// </summary>
    /// <param name="dongleId">The claiming dongle (its earlier claim is replaced).</param>
    /// <param name="port">The port.</param>
    /// <param name="owner">The other dongle that owns the port when the claim fails, else null.</param>
    /// <returns>True when the claim was made.</returns>
    public bool TryClaim(string dongleId, string port, out string? owner)
    {
        lock (_lock)
        {
            owner = _portByDongle.Where(p => p.Key != dongleId && string.Equals(p.Value, port, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Key).FirstOrDefault();
            if (owner is null)
            {
                _portByDongle[dongleId] = port;
            }

            return owner is null;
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
