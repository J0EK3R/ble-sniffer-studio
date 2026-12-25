// Chooses the MCP address a phone or another PC can use, and builds the Claude "mcpServers" document for the QR code.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.Host;

/// <summary>
/// One IPv4 address of this PC with what is needed to rank it.
/// </summary>
/// <param name="Address">The address.</param>
/// <param name="Type">Kind of the interface.</param>
/// <param name="Name">Interface name (virtual adapters are recognised by it).</param>
/// <param name="HasGateway">True when the interface has a default gateway.</param>
public sealed record LanCandidate(IPAddress Address, NetworkInterfaceType Type, string Name, bool HasGateway);

/// <summary>
/// Pure logic behind <see cref="ITokenAccess.McpAccess"/>: no network or settings access, so it is tested with plain data.
/// </summary>
public static class McpAccessBuilder
{
    /// <summary>
    /// Name of the server in the document; the same name "Copy claude command" registers.
    /// </summary>
    public const string ServerName = "ble-sniffer";

    // Interface names of virtual adapters that a phone cannot reach.
    private static readonly string[] VirtualPrefixes = ["docker", "veth", "virbr", "br-", "vmnet", "vethernet", "tun", "tap", "tailscale", "zt", "vboxnet", "utun"];

    /// <summary>
    /// Decides what the card can show.
    /// </summary>
    /// <param name="bindHost">The configured <c>[mcp] host</c>.</param>
    /// <param name="port">Bound port, 0 when there is no listener.</param>
    /// <param name="token">The current access token.</param>
    /// <param name="candidates">The IPv4 addresses of this PC.</param>
    public static McpAccessView Build(string bindHost, int port, string token, IEnumerable<LanCandidate> candidates)
    {
        if (port == 0)
        {
            return new McpAccessView(McpAccessState.NoListener);
        }

        if (IsLoopback(bindHost))
        {
            return new McpAccessView(McpAccessState.LoopbackOnly, Url(bindHost, port));
        }

        if (!IsWildcard(bindHost))
        {
            return Ready(bindHost, [], port, token); // a concrete address or name is used as it is
        }

        var ranked = Rank(candidates).Select(c => c.Address.ToString()).ToList();
        return ranked.Count == 0
            ? new McpAccessView(McpAccessState.NoAddress)
            : Ready(ranked[0], ranked.Skip(1).ToList(), port, token);
    }

    /// <summary>
    /// The IPv4 addresses of the interfaces that are up, with the facts the ranking needs.
    /// </summary>
    public static IReadOnlyList<LanCandidate> CurrentCandidates() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n =>
        {
            var props = n.GetIPProperties();
            var gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            return props.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => new LanCandidate(a.Address, n.NetworkInterfaceType, n.Name, gateway));
        }).ToList();

    // Usable addresses first: default gateway, then private range, then Ethernet / Wi-Fi.
    private static IEnumerable<LanCandidate> Rank(IEnumerable<LanCandidate> candidates) =>
        candidates.Where(IsUsable).OrderBy(c => c.HasGateway ? 0 : 1).ThenBy(c => IsPrivate(c.Address) ? 0 : 1)
            .ThenBy(c => c.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211 ? 0 : 1);

    // Drops loopback, link-local and virtual adapters.
    private static bool IsUsable(LanCandidate c)
    {
        var b = c.Address.GetAddressBytes();
        var linkLocal = b[0] == 169 && b[1] == 254;
        var virtualAdapter = VirtualPrefixes.Any(p => c.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return !IPAddress.IsLoopback(c.Address) && !linkLocal && !virtualAdapter && c.Type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);
    }

    // 10/8, 172.16/12, 192.168/16.
    private static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static bool IsLoopback(string host) => host is "127.0.0.1" or "localhost" or "::1" or "[::1]";

    private static bool IsWildcard(string host) => host is "0.0.0.0" or "::" or "[::]";

    // http://host:port/mcp, IPv6 literals in brackets.
    private static string Url(string host, int port) => $"http://{(host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host)}:{port}/mcp";

    // The finished answer with the JSON document.
    private static McpAccessView Ready(string host, IReadOnlyList<string> others, int port, string token)
    {
        var url = Url(host, port);
        return new McpAccessView(McpAccessState.Ready, url, others, Payload(url, token));
    }

    /// <summary>
    /// The document as <c>.mcp.json</c> holds it: <c>{"mcpServers":{"ble-sniffer":{"type":"http","url":...,"headers":{...}}}}</c>.
    /// </summary>
    internal static string Payload(string url, string token)
    {
        var doc = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [ServerName] = new JsonObject
                {
                    ["type"] = "http",
                    ["url"] = url,
                    ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token },
                },
            },
        };
        var json = doc.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // keep the text pure ASCII (non-ASCII characters as \uXXXX escapes): scanners read it without a character set marker
        return string.Concat(json.Select(ch => ch > 127 ? $"\\u{(int)ch:x4}" : ch.ToString()));
    }
}
