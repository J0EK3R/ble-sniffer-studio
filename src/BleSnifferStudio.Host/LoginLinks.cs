// Host names under which the listener can be reached, for the login link the CLI prints.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BleSnifferStudio.Host;

/// <summary>
/// Chooses the host part of login links.
/// </summary>
public static class LoginLinks
{
    /// <summary>
    /// Hosts for a bind address: loopback gives <c>localhost</c>; a wildcard gives the machine name and every local IPv4
    /// address; any other address is used as it is.
    /// </summary>
    /// <param name="bindHost">The configured <c>[mcp] host</c>.</param>
    /// <param name="local">The IPv4 addresses of this machine.</param>
    /// <param name="machineName">The computer name.</param>
    public static IReadOnlyList<string> Hosts(string bindHost, IEnumerable<IPAddress> local, string machineName)
    {
        if (bindHost is "127.0.0.1" or "localhost" or "::1")
        {
            return ["localhost"];
        }

        if (bindHost is "0.0.0.0" or "::" or "[::]")
        {
            return [machineName.ToLowerInvariant(), .. local.Select(a => a.ToString())];
        }

        return [bindHost];
    }

    /// <summary>
    /// Non-loopback IPv4 addresses of the interfaces that are up.
    /// </summary>
    public static IEnumerable<IPAddress> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork);
}
