// Tests of the MCP access chooser (address ranking, loopback hint, payload) and of its use by the token service.

using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class McpAccessBuilderTests
{
    private const string Token = "dummy-token";

    private static LanCandidate Lan(string ip, string name = "eth0", NetworkInterfaceType type = NetworkInterfaceType.Ethernet, bool gateway = true) =>
        new(IPAddress.Parse(ip), type, name, gateway);

    /// <summary>
    /// A wildcard listener gives the gateway / private address; docker, link-local and tunnels are ignored; the rest is listed.
    /// </summary>
    [Fact]
    public void WildcardPicksTheGatewayAddressAndIgnoresVirtualOnes()
    {
        var view = McpAccessBuilder.Build("0.0.0.0", 8780, Token,
        [
            Lan("172.17.0.1", "docker0"), Lan("169.254.3.4", "eth1"), Lan("100.64.0.9", "tailscale0", NetworkInterfaceType.Tunnel),
            Lan("10.0.0.5", "eth2", gateway: false), Lan("192.168.1.20", "wlan0", NetworkInterfaceType.Wireless80211), Lan("127.0.0.1", "lo", NetworkInterfaceType.Loopback),
        ]);
        Assert.Equal(McpAccessState.Ready, view.State);
        Assert.Equal("http://192.168.1.20:8780/mcp", view.Url);
        Assert.Equal(["10.0.0.5"], view.Others);
    }

    /// <summary>
    /// Without a gateway the private range wins over a public address.
    /// </summary>
    [Fact]
    public void PrivateRangeBeatsPublicWithoutGateway()
    {
        var view = McpAccessBuilder.Build("::", 1, Token, [Lan("8.8.4.4", gateway: false), Lan("192.168.1.2", gateway: false)]);
        Assert.Equal("http://192.168.1.2:1/mcp", view.Url);
    }

    /// <summary>
    /// A listener that only serves this PC gives the loopback address and no payload (the card shows a hint).
    /// </summary>
    [Theory]
    [InlineData("127.0.0.1", "http://127.0.0.1:8780/mcp")]
    [InlineData("localhost", "http://localhost:8780/mcp")]
    [InlineData("::1", "http://[::1]:8780/mcp")]
    public void LoopbackHostGivesTheHintState(string host, string url)
    {
        var view = McpAccessBuilder.Build(host, 8780, Token, [Lan("192.168.1.20")]);
        Assert.Equal(McpAccessState.LoopbackOnly, view.State);
        Assert.Equal(url, view.Url);
        Assert.Null(view.Payload);
    }

    /// <summary>
    /// A concrete bind address is used as it is; port 0 and no usable address give messages without a payload.
    /// </summary>
    [Fact]
    public void ConcreteHostNoListenerAndNoAddress()
    {
        Assert.Equal("http://192.168.7.7:9/mcp", McpAccessBuilder.Build("192.168.7.7", 9, Token, []).Url);
        Assert.Equal(McpAccessState.NoListener, McpAccessBuilder.Build("0.0.0.0", 0, Token, [Lan("192.168.1.20")]).State);
        var none = McpAccessBuilder.Build("0.0.0.0", 9, Token, [Lan("172.17.0.1", "docker0")]);
        Assert.Equal(McpAccessState.NoAddress, none.State);
        Assert.Null(none.Payload);
    }

    /// <summary>
    /// The document parses back to the server entry, also for a token with quotes, backslash and non-ASCII characters.
    /// </summary>
    [Fact]
    public void PayloadIsTheMcpServersDocument()
    {
        const string odd = "a\"b\\c\u00e4\u20ac";
        var view = McpAccessBuilder.Build("0.0.0.0", 8780, odd, [Lan("192.168.1.20")]);
        var server = JsonNode.Parse(view.Payload!)!["mcpServers"]!["ble-sniffer"]!;
        Assert.Equal("http", (string?)server["type"]);
        Assert.Equal("http://192.168.1.20:8780/mcp", (string?)server["url"]);
        Assert.Equal("Bearer " + odd, (string?)server["headers"]!["Authorization"]);
        Assert.DoesNotContain(odd, view.Url!);
        Assert.All(view.Payload!, ch => Assert.True(ch < 128)); // pure ASCII, so the QR code needs no ECI segment
    }

    /// <summary>
    /// The text form never shows the payload.
    /// </summary>
    [Fact]
    public void ToStringIsRedacted()
    {
        var view = McpAccessBuilder.Build("0.0.0.0", 8780, Token, [Lan("192.168.1.20")]);
        Assert.DoesNotContain(Token, view.ToString());
    }

    // Collects log text.
    private sealed class Capture : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    private static TokenService Service(Settings settings, Capture log) =>
        new(settings, "none.toml", null, null, null, new LoginCodes(), log, () => 8780, () => [Lan("192.168.1.20")]);

    /// <summary>
    /// The service reads the token at call time (a regenerated token is in the next code), writes nothing to the log, and
    /// answers "not available" without a token or with <c>--no-auth</c>.
    /// </summary>
    [Fact]
    public void ServiceUsesTheCurrentTokenLogsNothingAndHonoursNoAuth()
    {
        var log = new Capture();
        var settings = new Settings { McpToken = Token };
        settings.Mcp.Host = "0.0.0.0";
        var service = Service(settings, log);
        Assert.Contains(Token, service.McpAccess().Payload);
        settings.McpToken = "second-token";
        Assert.Contains("second-token", service.McpAccess().Payload);
        Assert.Empty(log.Lines);

        settings.NoAuth = true;
        Assert.Equal(McpAccessState.NotAvailable, service.McpAccess().State);
        settings.NoAuth = false;
        settings.McpToken = null;
        Assert.Equal(McpAccessState.NotAvailable, service.McpAccess().State);
    }
}
