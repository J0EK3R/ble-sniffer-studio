// The identity of this computer as seen by the Host rule of the open web UI: its machine name, its own DNS suffixes and
// its own IP addresses. Everything is read locally (no DNS lookups, no network traffic) and cached, so a request costs
// one volatile read and a few string compares.

using System.Net;
using System.Net.NetworkInformation;

namespace BleSnifferStudio.Host;

/// <summary>
/// What the Host rule needs to know about this computer.
/// </summary>
public interface IHostIdentity
{
    /// <summary>
    /// The machine name: first label only, lower case.
    /// </summary>
    string MachineName { get; }

    /// <summary>
    /// The DNS suffixes this computer lives in (lower case, without dots, for example <c>fritz.box</c> and <c>local</c>).
    /// </summary>
    IReadOnlyCollection<string> Suffixes { get; }

    /// <summary>
    /// True when <paramref name="address"/> is one of the addresses of this computer.
    /// </summary>
    bool IsOwnAddress(IPAddress address);
}

/// <summary>
/// A fixed identity, used by tests and by the <c>machineName</c> constructor of <see cref="WebAuth"/>.
/// </summary>
/// <param name="Name">The machine name (reduced to its first label).</param>
/// <param name="DnsSuffixes">The suffixes (normalised on creation).</param>
/// <param name="Addresses">The own IP addresses.</param>
public sealed record FixedHostIdentity(string Name, IReadOnlyCollection<string>? DnsSuffixes = null, IReadOnlyCollection<IPAddress>? Addresses = null) : IHostIdentity
{
    /// <inheritdoc />
    public string MachineName { get; } = HostSnapshot.FirstLabel(Name);

    /// <inheritdoc />
    public IReadOnlyCollection<string> Suffixes { get; } = HostSnapshot.Normalise(DnsSuffixes ?? []);

    /// <inheritdoc />
    public bool IsOwnAddress(IPAddress address) => HostSnapshot.Contains(Addresses ?? [], address);
}

/// <summary>
/// One immutable collection of names and addresses, plus the helpers that clean the raw OS data.
/// </summary>
/// <param name="MachineName">The machine name, first label, lower case.</param>
/// <param name="Suffixes">Normalised DNS suffixes.</param>
/// <param name="Addresses">The own IP addresses.</param>
public sealed record HostSnapshot(string MachineName, IReadOnlyCollection<string> Suffixes, IReadOnlyCollection<IPAddress> Addresses)
{
    /// <summary>
    /// The snapshot used when nothing could be collected: only the bare name, localhost and loopback will match (fail closed).
    /// </summary>
    public static HostSnapshot Empty { get; } = new(FirstLabel(Environment.MachineName), [], []);

    /// <summary>
    /// The first label of a name, lower case (<c>Claude-Pi.fritz.box</c> gives <c>claude-pi</c>).
    /// </summary>
    public static string FirstLabel(string name) => name.Trim().Split('.')[0].ToLowerInvariant();

    /// <summary>
    /// Lower-cases and trims the suffixes, removes leading and trailing dots, and drops empty entries, entries without
    /// a letter (an IP address or a number) and duplicates.
    /// </summary>
    public static IReadOnlyCollection<string> Normalise(IEnumerable<string> raw) => raw
        .Select(s => s.Trim().Trim('.').ToLowerInvariant())
        .Where(s => s.Any(char.IsLetter))
        .Distinct()
        .ToArray();

    /// <summary>
    /// Reads the <c>search</c> and <c>domain</c> lines of a <c>resolv.conf</c> file; comments and other lines are ignored.
    /// </summary>
    public static IEnumerable<string> ParseResolvConf(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1 && parts[0] is "search" or "domain")
            {
                foreach (var suffix in parts.Skip(1).TakeWhile(p => !p.StartsWith('#')))
                {
                    yield return suffix;
                }
            }
        }
    }

    /// <summary>
    /// The address without IPv6 scope id and with an IPv4-mapped IPv6 address turned into IPv4.
    /// </summary>
    public static IPAddress Canonical(IPAddress address)
    {
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return plain.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && plain.ScopeId != 0
            ? new IPAddress(plain.GetAddressBytes())
            : plain;
    }

    /// <summary>
    /// True when <paramref name="address"/> is in the list (compared in canonical form).
    /// </summary>
    public static bool Contains(IEnumerable<IPAddress> own, IPAddress address)
    {
        var wanted = Canonical(address);
        return own.Any(a => Canonical(a).Equals(wanted));
    }

    /// <summary>
    /// Collects the real data of this computer from the OS (local reads only). Parts that fail are left out.
    /// </summary>
    public static HostSnapshot CollectFromSystem()
    {
        var suffixes = new List<string> { "local" }; // mDNS (Avahi, Bonjour): claude-pi.local
        var addresses = new List<IPAddress>();
        Try(() => suffixes.Add(IPGlobalProperties.GetIPGlobalProperties().DomainName));
        Try(() => suffixes.AddRange(ParseResolvConf(File.ReadAllLines("/etc/resolv.conf"))));
        Try(() =>
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
            {
                var props = nic.GetIPProperties();
                suffixes.Add(props.DnsSuffix);
                addresses.AddRange(props.UnicastAddresses.Select(u => u.Address));
            }
        });
        return new HostSnapshot(FirstLabel(Environment.MachineName), Normalise(suffixes), addresses);
    }

    // Runs one collection step; an OS that does not support it (or refuses) simply contributes nothing.
    private static void Try(Action step)
    {
        try
        {
            step();
        }
        catch (Exception)
        {
            // fail closed: fewer known names means more login pages, never fewer
        }
    }
}

/// <summary>
/// The real identity: a cached <see cref="HostSnapshot"/> that is refreshed after a minute or after a network change.
/// </summary>
public sealed class SystemHostIdentity : IHostIdentity
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private readonly Func<HostSnapshot> _collect;
    private readonly TimeProvider _time;
    private volatile Entry? _entry;
    private int _refreshing; // 1 while one thread rebuilds; the others keep using the old snapshot
    private volatile bool _stale;

    // snapshot plus the time it was taken
    private sealed record Entry(HostSnapshot Snapshot, DateTimeOffset Taken);

    /// <summary>
    /// Creates the identity.
    /// </summary>
    /// <param name="collect">Collector of the data (default: the OS), replaceable in tests.</param>
    /// <param name="time">Clock, replaceable in tests.</param>
    /// <param name="watchNetwork">Mark the snapshot stale when the OS reports an address change (not in tests).</param>
    public SystemHostIdentity(Func<HostSnapshot>? collect = null, TimeProvider? time = null, bool watchNetwork = false)
    {
        _collect = collect ?? HostSnapshot.CollectFromSystem;
        _time = time ?? TimeProvider.System;
        if (watchNetwork)
        {
            try
            {
                NetworkChange.NetworkAddressChanged += (_, _) => _stale = true;
            }
            catch (Exception)
            {
                // not supported here: the time limit is the fallback
            }
        }
    }

    /// <inheritdoc />
    public string MachineName => Current().MachineName;

    /// <inheritdoc />
    public IReadOnlyCollection<string> Suffixes => Current().Suffixes;

    /// <inheritdoc />
    public bool IsOwnAddress(IPAddress address) => HostSnapshot.Contains(Current().Addresses, address);

    // The current snapshot; rebuilds it when it is missing, too old or marked stale. Never throws.
    private HostSnapshot Current()
    {
        var entry = _entry;
        if (entry is not null && !_stale && _time.GetUtcNow() - entry.Taken < Ttl)
        {
            return entry.Snapshot;
        }

        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
        {
            return entry?.Snapshot ?? HostSnapshot.Empty; // another thread is rebuilding
        }

        try
        {
            _stale = false;
            var snapshot = _collect();
            _entry = new Entry(snapshot, _time.GetUtcNow());
            return snapshot;
        }
        catch (Exception)
        {
            // keep the previous data (or the empty, fail-closed one) and try again after the next time limit
            var kept = entry?.Snapshot ?? HostSnapshot.Empty;
            _entry = new Entry(kept, _time.GetUtcNow());
            return kept;
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }
}
