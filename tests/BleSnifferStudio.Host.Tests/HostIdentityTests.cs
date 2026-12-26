// The identity provider of the Host rule: raw data cleaning, own-address check and the cache.

using System.Net;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class HostIdentityTests
{
    /// <summary>
    /// The search and domain lines of resolv.conf give suffixes; comments and other lines do not.
    /// </summary>
    [Fact]
    public void ResolvConfIsParsed()
    {
        string[] lines = ["# generated", "nameserver 192.168.0.1", "search fritz.box example.org # comment", "domain x.y", "", "search"];
        Assert.Equal(["fritz.box", "example.org", "x.y"], HostSnapshot.ParseResolvConf(lines));
    }

    /// <summary>
    /// Suffixes are lower-cased and trimmed of dots and blanks; empty, numeric and duplicate entries vanish.
    /// </summary>
    [Fact]
    public void SuffixesAreNormalised() =>
        Assert.Equal(["fritz.box", "local"], HostSnapshot.Normalise([" Fritz.Box. ", ".local", "", "  ", "192.168.0", "FRITZ.BOX"]));

    /// <summary>
    /// A scope id is ignored and an IPv4-mapped IPv6 address equals its IPv4 form.
    /// </summary>
    [Fact]
    public void AddressesCompareInCanonicalForm()
    {
        var own = new[] { IPAddress.Parse("fe80::1%eth0"), IPAddress.Parse("192.168.0.47") };
        Assert.True(HostSnapshot.Contains(own, IPAddress.Parse("fe80::1")));
        Assert.True(HostSnapshot.Contains(own, IPAddress.Parse("::ffff:192.168.0.47")));
        Assert.False(HostSnapshot.Contains(own, IPAddress.Parse("192.168.0.48")));
    }

    // A clock the test can move.
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>
    /// The collector runs once within the time limit and again after it.
    /// </summary>
    [Fact]
    public void SnapshotIsCachedForAMinute()
    {
        var time = new FakeTime();
        var calls = 0;
        var identity = new SystemHostIdentity(() => { calls++; return new HostSnapshot("pi", ["local"], []); }, time);
        Assert.Equal("pi", identity.MachineName);
        Assert.Contains("local", identity.Suffixes);
        Assert.Equal(1, calls);
        time.Now += TimeSpan.FromSeconds(61);
        Assert.Equal("pi", identity.MachineName);
        Assert.Equal(2, calls);
    }

    /// <summary>
    /// A failing refresh keeps the previous data.
    /// </summary>
    [Fact]
    public void FailingRefreshKeepsTheOldSnapshot()
    {
        var time = new FakeTime();
        var fail = false;
        var identity = new SystemHostIdentity(() => fail ? throw new InvalidOperationException() : new HostSnapshot("pi", ["fritz.box"], []), time);
        Assert.Contains("fritz.box", identity.Suffixes);
        fail = true;
        time.Now += TimeSpan.FromMinutes(2);
        Assert.Contains("fritz.box", identity.Suffixes);
    }

    /// <summary>
    /// A first collection that throws fails closed: no suffixes, no addresses.
    /// </summary>
    [Fact]
    public void FailingFirstCollectionFailsClosed()
    {
        var identity = new SystemHostIdentity(() => throw new InvalidOperationException(), new FakeTime());
        Assert.Empty(identity.Suffixes);
        Assert.False(identity.IsOwnAddress(IPAddress.Parse("192.168.0.47")));
        Assert.False(RequestHardening.OpenLoginHost("claude-pi.fritz.box", identity));
    }

    /// <summary>
    /// The real provider works on this computer: it knows its name and the loopback address.
    /// </summary>
    [Fact]
    public void RealProviderKnowsThisComputer()
    {
        var identity = new SystemHostIdentity();
        Assert.Equal(Environment.MachineName.Split('.')[0].ToLowerInvariant(), identity.MachineName);
        Assert.Contains("local", identity.Suffixes);
        Assert.True(RequestHardening.OpenLoginHost("127.0.0.1", identity));
        Assert.True(RequestHardening.OpenLoginHost(identity.MachineName, identity));
    }
}
