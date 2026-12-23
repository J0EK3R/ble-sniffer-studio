// What is known about the GATT database of one peer device, learned from the discovery responses seen on the air.
//
// Used on the analyzer thread only (under the analyzer lock). Reads for the UI go through Snapshot, which copies.
// Bounded: at most MaxEntries attributes per device; the analyzer keeps at most 16 devices (least recently used goes).

namespace BleSnifferStudio.Dissection;

/// <summary>
/// One row of a GATT map for display.
/// </summary>
/// <param name="Handle">Attribute handle.</param>
/// <param name="EndHandle">Last handle of a service, otherwise the handle.</param>
/// <param name="Kind">service, characteristic, value, descriptor or other.</param>
/// <param name="Uuid">UUID text (null if unknown).</param>
/// <param name="Name">Well known name of the UUID (null if none).</param>
/// <param name="Properties">Characteristic properties text (null for other kinds).</param>
/// <param name="Service">UUID of the containing service (null if unknown).</param>
/// <param name="Quality">discovered, cached or inferred.</param>
public sealed record GattEntry(int Handle, int EndHandle, string Kind, string? Uuid, string? Name, string? Properties, string? Service,
    string Quality);

/// <summary>
/// The GATT map of one peer device.
/// </summary>
/// <param name="Peer">Key of the device (advertiser address, or the access address when the address is not known).</param>
/// <param name="DeviceName">Value of the Device Name characteristic if it was read.</param>
/// <param name="Entries">Attributes ordered by handle.</param>
/// <param name="Truncated">True if the list was cut at the requested limit.</param>
public sealed record GattMapSnapshot(string Peer, string? DeviceName, IReadOnlyList<GattEntry> Entries, bool Truncated);

/// <summary>
/// The attribute table learned for one peer device.
/// </summary>
internal sealed class GattCache(string key)
{
    /// <summary>
    /// Attributes kept per device.
    /// </summary>
    public const int MaxEntries = 2048;

    private sealed record Entry(AttributeRef Ref, int LearnedIn);

    private readonly Dictionary<ushort, Entry> _entries = [];

    /// <summary>
    /// Peer key.
    /// </summary>
    public string Key { get; } = key;

    /// <summary>
    /// Use counter for least-recently-used eviction.
    /// </summary>
    public long LastUsed { get; set; }

    /// <summary>
    /// Device name read from the Device Name characteristic.
    /// </summary>
    public string? DeviceName { get; set; }

    /// <summary>
    /// Number of attributes.
    /// </summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Stores (or replaces) an attribute learned in connection <paramref name="connectionId"/>.
    /// </summary>
    public void Put(AttributeRef attribute, int connectionId)
    {
        if (_entries.Count >= MaxEntries && !_entries.ContainsKey(attribute.Handle))
        {
            return;
        }

        _entries[attribute.Handle] = new Entry(attribute, connectionId);
    }

    /// <summary>
    /// Stores the attribute unless the handle is known already (a weaker source never replaces a stronger one).
    /// </summary>
    public void PutIfAbsent(AttributeRef attribute, int connectionId)
    {
        if (!_entries.ContainsKey(attribute.Handle))
        {
            Put(attribute, connectionId);
        }
    }

    /// <summary>
    /// The attribute for <paramref name="handle"/> as seen from connection <paramref name="connectionId"/>, or null.
    /// </summary>
    public AttributeRef? Resolve(ushort handle, int connectionId)
    {
        if (!_entries.TryGetValue(handle, out var entry))
        {
            return null;
        }

        return entry.Ref with { ServiceUuid = ServiceOf(handle) ?? entry.Ref.ServiceUuid, Quality = QualityOf(entry, connectionId) };
    }

    // The UUID of the service whose range contains the handle.
    private Uuid? ServiceOf(ushort handle)
    {
        Entry? best = null;
        foreach (var entry in _entries.Values)
        {
            if (entry.Ref.Kind == AttrKind.Service && entry.Ref.Handle <= handle && handle <= entry.Ref.EndHandle
                && (best is null || entry.Ref.Handle > best.Ref.Handle))
            {
                best = entry;
            }
        }

        return best?.Ref.Uuid;
    }

    private static AttrQuality QualityOf(Entry entry, int connectionId) =>
        entry.Ref.Quality == AttrQuality.Inferred ? AttrQuality.Inferred
        : entry.LearnedIn == connectionId ? AttrQuality.Discovered : AttrQuality.Cached;

    /// <summary>
    /// Copy of the table for display.
    /// </summary>
    public GattMapSnapshot Snapshot(int connectionId, int limit)
    {
        var rows = new List<GattEntry>();
        foreach (var handle in _entries.Keys.Order())
        {
            if (rows.Count >= limit)
            {
                return new GattMapSnapshot(Key, DeviceName, rows, true);
            }

            var a = Resolve(handle, connectionId)!;
            var name = a.Uuid is { } u ? BleNames.Uuid(u) : null;
            rows.Add(new GattEntry(a.Handle, a.EndHandle, KindName(a.Kind), a.Uuid?.ToString(), name,
                a.Kind is AttrKind.CharacteristicDeclaration or AttrKind.CharacteristicValue ? BleNames.CharacteristicProperties(a.Properties) : null,
                a.ServiceUuid?.ToString(), a.Quality.ToString().ToLowerInvariant()));
        }

        return new GattMapSnapshot(Key, DeviceName, rows, false);
    }

    private static string KindName(AttrKind kind) => kind switch
    {
        AttrKind.Service => "service",
        AttrKind.CharacteristicDeclaration => "characteristic",
        AttrKind.CharacteristicValue => "value",
        AttrKind.Descriptor => "descriptor",
        _ => "other",
    };
}
