// The Host rule of the open web UI: which names and addresses may use it without a login.

using System.Net;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class HostRuleTests
{
    /// <summary>
    /// The test computer: claude-pi in the domains fritz.box and local, addresses 192.168.0.47 and fe80::1.
    /// </summary>
    public static readonly IHostIdentity Pi = new FixedHostIdentity("claude-pi", ["fritz.box", "local"],
        [IPAddress.Parse("192.168.0.47"), IPAddress.Parse("fe80::1")]);

    /// <summary>
    /// Every name and address a person types on the LAN opens the UI.
    /// </summary>
    [Theory]
    [InlineData("claude-pi")]
    [InlineData("CLAUDE-PI:8780")]
    [InlineData("claude-pi.fritz.box")]
    [InlineData("Claude-Pi.Fritz.Box:8780")]
    [InlineData("claude-pi.fritz.box.")]
    [InlineData("claude-pi.fritz.box.:8780")]
    [InlineData("claude-pi.local")]
    [InlineData("claude-pi.")]
    [InlineData("localhost")]
    [InlineData("LOCALHOST:8780")]
    [InlineData("localhost.")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:8780")]
    [InlineData("127.0.0.5")]
    [InlineData("[::1]")]
    [InlineData("[::1]:8780")]
    [InlineData("192.168.0.47:8780")]
    [InlineData("[fe80::1]:8780")]
    [InlineData("[FE80::1]")]
    public void OwnNamesAndAddressesAreOpen(string host) => Assert.True(RequestHardening.OpenLoginHost(host, Pi));

    /// <summary>
    /// Foreign names, foreign addresses and malformed values keep the login.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("claude-pi.evil.example")]
    [InlineData("claude-pi.evil.example.")]
    [InlineData("claude-pi.fritz.box.evil.example")]
    [InlineData("claude-pi.example.com")]
    [InlineData("claude-pi-evil.com")]
    [InlineData("evilclaude-pi")]
    [InlineData("other.fritz.box")]
    [InlineData("fritz.box")]
    [InlineData("evil.localhost")]
    [InlineData("8.8.8.8")]
    [InlineData("192.168.0.99")]
    [InlineData("[2001:db8::5]:8780")]
    [InlineData("claude-pi..fritz.box")]
    [InlineData("claude-pi.fritz.box..")]
    [InlineData("claude-pi:abc")]
    [InlineData("claude-pi:80:80")]
    [InlineData("[::1")]
    [InlineData("[::1]x")]
    [InlineData("claude-pi@evil.example")]
    [InlineData("claude-pi evil")]
    [InlineData("claude-pi.fritz.box:123456")]
    public void ForeignAndMalformedHostsKeepTheLogin(string host) => Assert.False(RequestHardening.OpenLoginHost(host, Pi));

    /// <summary>
    /// Without any known suffix only the bare name, localhost and loopback (and own addresses) open the UI.
    /// </summary>
    [Fact]
    public void EmptySuffixSetAcceptsOnlyTheBareName()
    {
        var bare = new FixedHostIdentity("claude-pi");
        Assert.True(RequestHardening.OpenLoginHost("claude-pi", bare));
        Assert.True(RequestHardening.OpenLoginHost("127.0.0.1", bare));
        Assert.False(RequestHardening.OpenLoginHost("claude-pi.fritz.box", bare));
        Assert.False(RequestHardening.OpenLoginHost("192.168.0.47", bare));
    }

    /// <summary>
    /// A machine name that carries its domain is reduced to the first label.
    /// </summary>
    [Fact]
    public void MachineNameWithDomainUsesTheFirstLabel()
    {
        var identity = new FixedHostIdentity("Claude-Pi.fritz.box", ["fritz.box"]);
        Assert.Equal("claude-pi", identity.MachineName);
        Assert.True(RequestHardening.OpenLoginHost("claude-pi.fritz.box", identity));
    }
}
