// The Host rule of the open web UI: which names and addresses may use it without a login.

using System.Net;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class HostRuleTests
{
    /// <summary>
    /// The test computer: mypc in the domains example.lan and local, addresses 192.0.2.47 and fe80::1.
    /// </summary>
    public static readonly IHostIdentity Pi = new FixedHostIdentity("mypc", ["example.lan", "local"],
        [IPAddress.Parse("192.0.2.47"), IPAddress.Parse("fe80::1")]);

    /// <summary>
    /// Every name and address a person types on the LAN opens the UI.
    /// </summary>
    [Theory]
    [InlineData("mypc")]
    [InlineData("MYPC:8780")]
    [InlineData("mypc.example.lan")]
    [InlineData("Mypc.Example.Lan:8780")]
    [InlineData("mypc.example.lan.")]
    [InlineData("mypc.example.lan.:8780")]
    [InlineData("mypc.local")]
    [InlineData("mypc.")]
    [InlineData("localhost")]
    [InlineData("LOCALHOST:8780")]
    [InlineData("localhost.")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:8780")]
    [InlineData("127.0.0.5")]
    [InlineData("[::1]")]
    [InlineData("[::1]:8780")]
    [InlineData("192.0.2.47:8780")]
    [InlineData("[fe80::1]:8780")]
    [InlineData("[FE80::1]")]
    public void OwnNamesAndAddressesAreOpen(string host) => Assert.True(RequestHardening.OpenLoginHost(host, Pi));

    /// <summary>
    /// Foreign names, foreign addresses and malformed values keep the login.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("mypc.evil.example")]
    [InlineData("mypc.evil.example.")]
    [InlineData("mypc.example.lan.evil.example")]
    [InlineData("mypc.example.com")]
    [InlineData("mypc-evil.com")]
    [InlineData("evilmypc")]
    [InlineData("other.example.lan")]
    [InlineData("example.lan")]
    [InlineData("evil.localhost")]
    [InlineData("8.8.8.8")]
    [InlineData("192.0.2.99")]
    [InlineData("[2001:db8::5]:8780")]
    [InlineData("mypc..example.lan")]
    [InlineData("mypc.example.lan..")]
    [InlineData("mypc:abc")]
    [InlineData("mypc:80:80")]
    [InlineData("[::1")]
    [InlineData("[::1]x")]
    [InlineData("mypc@evil.example")]
    [InlineData("mypc evil")]
    [InlineData("mypc.example.lan:123456")]
    public void ForeignAndMalformedHostsKeepTheLogin(string host) => Assert.False(RequestHardening.OpenLoginHost(host, Pi));

    /// <summary>
    /// Without any known suffix only the bare name, localhost and loopback (and own addresses) open the UI.
    /// </summary>
    [Fact]
    public void EmptySuffixSetAcceptsOnlyTheBareName()
    {
        var bare = new FixedHostIdentity("mypc");
        Assert.True(RequestHardening.OpenLoginHost("mypc", bare));
        Assert.True(RequestHardening.OpenLoginHost("127.0.0.1", bare));
        Assert.False(RequestHardening.OpenLoginHost("mypc.example.lan", bare));
        Assert.False(RequestHardening.OpenLoginHost("192.0.2.47", bare));
    }

    /// <summary>
    /// A machine name that carries its domain is reduced to the first label.
    /// </summary>
    [Fact]
    public void MachineNameWithDomainUsesTheFirstLabel()
    {
        var identity = new FixedHostIdentity("Mypc.example.lan", ["example.lan"]);
        Assert.Equal("mypc", identity.MachineName);
        Assert.True(RequestHardening.OpenLoginHost("mypc.example.lan", identity));
    }
}
