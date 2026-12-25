// Cheap protections applied to every response of the listener: response headers and the Host header allow-list.

using System.Net;
using Microsoft.AspNetCore.Http;

namespace BleSnifferStudio.Host;

/// <summary>
/// Security headers for all answers and the Host rule against DNS rebinding.
/// </summary>
public static class RequestHardening
{
    /// <summary>
    /// Adds <c>Referrer-Policy: same-origin</c> (nothing is sent to other sites, so a login link in the address bar
    /// never leaves) and <c>X-Frame-Options: DENY</c> (no framing of the UI). The desktop window does not use HTTP and
    /// is not affected.
    /// </summary>
    /// <remarks>
    /// <c>no-referrer</c> must not be used: it makes the browser send <c>Origin: null</c> with form posts, which the
    /// origin check (correctly) refuses, so login, logout and "new token" would fail. With <c>same-origin</c> the own
    /// forms carry their real Origin while cross-site requests carry no referrer at all.
    /// </remarks>
    public static void AddHeaders(HttpResponse response)
    {
        response.Headers["Referrer-Policy"] = "same-origin";
        response.Headers["X-Frame-Options"] = "DENY";
    }

    /// <summary>
    /// True when the Host header may be answered. A listener bound to the loopback address only answers requests for
    /// <c>localhost</c>, <c>127.0.0.1</c> and <c>[::1]</c> (any port): a page of another site that was re-pointed at this
    /// address by DNS carries its own name and is refused. A listener open to the LAN accepts every name.
    /// </summary>
    /// <param name="hostHeader">The Host header value (name and optional port).</param>
    /// <param name="boundToLoopback">The listener only listens on the loopback address.</param>
    public static bool HostAllowed(string hostHeader, bool boundToLoopback)
    {
        if (!boundToLoopback)
        {
            return true;
        }

        var name = hostHeader.StartsWith('[') ? hostHeader[..(hostHeader.IndexOf(']') + 1)] : hostHeader.Split(':')[0];
        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name is "127.0.0.1" or "[::1]";
    }

    /// <summary>
    /// True when a request for this Host may use the web UI without a login while the login is switched off. Only the
    /// names a person types on the LAN qualify: an IP literal, <c>localhost</c>, or a name whose first label is the
    /// machine name (<c>claude-pi</c>, <c>claude-pi.fritz.box</c>, <c>claude-pi.local</c>). Any other name could be an
    /// attacker's domain re-pointed at this address (DNS rebinding); there Origin equals Host, so the Origin check
    /// cannot help, and the login stays in force.
    /// </summary>
    /// <param name="hostHeader">The Host header value (name and optional port).</param>
    /// <param name="machineName">The machine name of this computer.</param>
    public static bool OpenLoginHost(string hostHeader, string machineName)
    {
        var name = hostHeader.StartsWith('[') ? hostHeader[..(hostHeader.IndexOf(']') + 1)] : hostHeader.Split(':')[0];
        if (name.Length == 0)
        {
            return false; // no Host header at all: nothing to trust
        }

        // IPAddress.TryParse accepts IPv6 without brackets only, and refuses a bracketed literal
        if (IPAddress.TryParse(name.Trim('[', ']'), out _) || name.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var firstLabel = name.Split('.')[0];
        return machineName.Length > 0 && firstLabel.Equals(machineName.Split('.')[0], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <paramref name="address"/> is a loopback address.
    /// </summary>
    public static bool IsLoopback(IPAddress address) => IPAddress.IsLoopback(address);
}
