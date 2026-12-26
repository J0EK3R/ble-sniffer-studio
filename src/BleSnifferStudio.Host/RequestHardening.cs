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
    /// never leaves). While <paramref name="blockEmbedding"/> is on it also adds <c>X-Frame-Options: SAMEORIGIN</c> and
    /// <c>Content-Security-Policy: frame-ancestors 'self'</c> (only this site may frame the UI); while it is off (the
    /// default) neither header is sent, so the UI can be embedded. The framework's own defaults for both headers are
    /// switched off in the web server, so these are the only source. The desktop window does not use HTTP and is not affected.
    /// </summary>
    /// <param name="response">The response to add the headers to.</param>
    /// <param name="blockEmbedding">The <c>[web] block_embedding</c> option.</param>
    /// <remarks>
    /// <c>no-referrer</c> must not be used: it makes the browser send <c>Origin: null</c> with form posts, which the
    /// origin check (correctly) refuses, so login, logout and "new token" would fail. With <c>same-origin</c> the own
    /// forms carry their real Origin while cross-site requests carry no referrer at all.
    /// </remarks>
    public static void AddHeaders(HttpResponse response, bool blockEmbedding)
    {
        response.Headers["Referrer-Policy"] = "same-origin";
        if (blockEmbedding)
        {
            response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
        }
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
    /// names a person types on the LAN qualify: the bare machine name, the machine name plus one of the DNS suffixes of
    /// this computer (<c>claude-pi.fritz.box</c>, <c>claude-pi.local</c>), <c>localhost</c>, loopback addresses and the
    /// own IP addresses. Any other name could be an attacker's domain re-pointed at this address (DNS rebinding; there
    /// Origin equals Host, so the Origin check cannot help), and so could a foreign IP literal: the login stays in force.
    /// </summary>
    /// <param name="hostHeader">The Host header value (name and optional port).</param>
    /// <param name="identity">Machine name, DNS suffixes and addresses of this computer.</param>
    public static bool OpenLoginHost(string hostHeader, IHostIdentity identity)
    {
        if (!TryParseHost(hostHeader, out var name, out var address))
        {
            return false;
        }

        if (address is not null)
        {
            return IPAddress.IsLoopback(address) || identity.IsOwnAddress(address);
        }

        if (name == "localhost" || name == identity.MachineName)
        {
            return true;
        }

        // a suffix must follow the machine name as a whole label sequence: claude-pi.fritz.box, never claude-pi.fritz.box.evil.example
        return identity.Suffixes.Any(suffix => name == identity.MachineName + "." + suffix);
    }

    /// <summary>
    /// Splits a Host header into a lower-case name (one trailing dot removed) and, for an IP literal, its address.
    /// Refuses everything malformed: empty value, bad port, unbalanced brackets, several colons without brackets,
    /// empty labels, spaces.
    /// </summary>
    /// <param name="hostHeader">The Host header value.</param>
    /// <param name="name">The lower-case host name (or the IP text).</param>
    /// <param name="address">The address when the host is an IP literal, otherwise null.</param>
    internal static bool TryParseHost(string? hostHeader, out string name, out IPAddress? address)
    {
        name = "";
        address = null;
        var text = hostHeader?.Trim() ?? "";
        string host;
        string? port = null;
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                return false;
            }

            host = text[1..close];
            var rest = text[(close + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != ':')
                {
                    return false;
                }

                port = rest[1..];
            }

            if (!IPAddress.TryParse(host, out address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                address = null;
                return false; // brackets are for IPv6 literals only
            }

            name = host.ToLowerInvariant();
            return port is null || ValidPort(port);
        }

        var colons = text.Count(c => c == ':');
        if (colons > 1)
        {
            return false;
        }

        if (colons == 1)
        {
            var at = text.IndexOf(':');
            host = text[..at];
            if (!ValidPort(text[(at + 1)..]))
            {
                return false;
            }
        }
        else
        {
            host = text;
        }

        host = host.ToLowerInvariant();
        if (host.EndsWith('.'))
        {
            host = host[..^1]; // an absolute name: claude-pi.fritz.box.
        }

        if (host.Length == 0 || host.Split('.').Any(label => label.Length == 0 || !label.All(IsNameChar)))
        {
            return false;
        }

        name = host;
        if (host.All(c => char.IsAsciiDigit(c) || c == '.') && IPAddress.TryParse(host, out var v4))
        {
            address = v4; // an IPv4 literal
        }

        return true;
    }

    // Letters, digits, hyphen and underscore: the characters of a host name label.
    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    // A port is one to five digits.
    private static bool ValidPort(string port) => port.Length is >= 1 and <= 5 && port.All(char.IsAsciiDigit);

    /// <summary>
    /// True when <paramref name="address"/> is a loopback address.
    /// </summary>
    public static bool IsLoopback(IPAddress address) => IPAddress.IsLoopback(address);
}
