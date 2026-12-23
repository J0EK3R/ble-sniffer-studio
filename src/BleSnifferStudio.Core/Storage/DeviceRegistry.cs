// Registry of the devices seen on the air, with counters (port of devices.py).
//
// BLE devices are keyed by (advertiser address, address type) and only updated by advertising frames with a good
// CRC; XN297L devices by their TX address. The registry is a bounded LRU: when more than the limit exist, the
// least recently seen one is dropped. Not thread safe on its own (the engine guards it).

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Storage;

/// <summary>
/// Statistics of one device.
/// </summary>
public sealed class DeviceEntry
{
    /// <summary>
    /// "ble" or "xn".
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// "AA:BB:CC:DD:EE:FF,txadd" for BLE, the TX address hex for XN297L.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Last advertised name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Frames seen (including bad CRC).
    /// </summary>
    public int Count { get; set; }

    /// <summary>
    /// Frames with a failed CRC.
    /// </summary>
    public int CrcBad { get; set; }

    /// <summary>
    /// Host time of the first frame (UTC epoch ms).
    /// </summary>
    public long FirstMs { get; init; }

    /// <summary>
    /// Host time of the latest frame (UTC epoch ms).
    /// </summary>
    public long LastMs { get; set; }

    /// <summary>
    /// RSSI of the latest good frame.
    /// </summary>
    public int RssiLast { get; set; }

    /// <summary>
    /// Best RSSI of good frames.
    /// </summary>
    public int RssiMax { get; set; } = -128;

    /// <summary>
    /// Sum of the RSSI of good frames.
    /// </summary>
    public long RssiSum { get; set; }

    /// <summary>
    /// PDU type names seen.
    /// </summary>
    public SortedSet<string> Pdus { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Channels seen.
    /// </summary>
    public SortedSet<int> Channels { get; } = [];

    /// <summary>
    /// Ids of the dongles that heard the device (several dongles only; empty with a single dongle).
    /// </summary>
    public SortedSet<string> Dongles { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// JSON shape used by <c>list_devices</c>.
    /// </summary>
    public JsonObject ToJson()
    {
        var avg = Math.Round((double)RssiSum / Math.Max(1, Count - CrcBad), 1);
        var json = new JsonObject
        {
            ["kind"] = Kind, ["id"] = Id, ["count"] = Count, ["rssi_last"] = RssiLast, ["rssi_max"] = RssiMax,
            ["rssi_avg"] = avg, ["first_ms"] = FirstMs, ["last_ms"] = LastMs,
            ["pdus"] = new JsonArray(Pdus.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
            ["channels"] = new JsonArray(Channels.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        };
        if (!string.IsNullOrEmpty(Name))
        {
            json["name"] = Name;
        }

        if (CrcBad > 0)
        {
            json["crc_bad"] = CrcBad;
        }

        if (Dongles.Count > 0)
        {
            json["dongles"] = new JsonArray(Dongles.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray());
        }

        return json;
    }
}

/// <summary>
/// Bounded LRU table of devices.
/// </summary>
public sealed class DeviceRegistry(int limit = DeviceRegistry.LimitDefault)
{
    /// <summary>
    /// Default maximum number of devices.
    /// </summary>
    public const int LimitDefault = 500;

    private readonly Dictionary<string, LinkedListNode<DeviceEntry>> _index = new();
    private readonly LinkedList<DeviceEntry> _lru = new(); // least recently seen first

    /// <summary>
    /// Number of devices.
    /// </summary>
    public int Count => _index.Count;

    /// <summary>
    /// Forgets all devices.
    /// </summary>
    public void Clear()
    {
        _index.Clear();
        _lru.Clear();
    }

    // (kind, id) of the device a frame belongs to, or null if it has none.
    private static (string Kind, string Id)? KeyOf(Frame frame)
    {
        if (frame.Kind == FrameKinds.Ble && frame.CrcOk == true && frame.Decoded.Str("adv") is { } adv)
        {
            return (FrameKinds.Ble, $"{adv},{frame.Decoded.Int("tx") ?? 0}");
        }

        if (frame.Kind == FrameKinds.Xn && frame.Decoded.Str("addr") is { } addr)
        {
            return (FrameKinds.Xn, addr);
        }

        return null;
    }

    /// <summary>
    /// Counts <paramref name="frame"/> for its device (frames without a device are ignored).
    /// </summary>
    public void Update(Frame frame)
    {
        if (KeyOf(frame) is not { } key)
        {
            return;
        }

        var dictKey = key.Kind + "|" + key.Id;
        if (_index.TryGetValue(dictKey, out var node))
        {
            _lru.Remove(node);
            _lru.AddLast(node);
        }
        else
        {
            node = _lru.AddLast(new DeviceEntry { Kind = key.Kind, Id = key.Id, FirstMs = frame.TMs });
            _index[dictKey] = node;
        }

        var entry = node.Value;
        entry.Count++;
        entry.LastMs = frame.TMs;
        entry.Channels.Add(frame.Channel ?? 0);
        if (frame.Dongle is not null)
        {
            entry.Dongles.Add(frame.Dongle);
        }

        if (frame.Decoded.Str("pdu") is { Length: > 0 } pdu)
        {
            entry.Pdus.Add(pdu);
        }

        if (frame.Decoded.Str("name") is { Length: > 0 } name)
        {
            entry.Name = name;
        }

        if (frame.CrcOk == true)
        {
            var rssi = frame.Rssi ?? 0;
            entry.RssiLast = rssi;
            entry.RssiMax = Math.Max(entry.RssiMax, rssi);
            entry.RssiSum += rssi;
        }
        else
        {
            entry.CrcBad++;
        }

        while (_index.Count > limit)
        {
            var oldest = _lru.First!;
            _index.Remove(oldest.Value.Kind + "|" + oldest.Value.Id);
            _lru.RemoveFirst();
        }
    }

    /// <summary>
    /// Returns the matching entries (sorted, limited) and the total number of matches for <c>list_devices</c>.
    /// </summary>
    public (List<DeviceEntry> Entries, int Total) Query(string kind = "all", int? minRssi = null, double? seenWithinS = null,
        string sort = "last_seen", int limit = 30, long nowMs = 0)
    {
        IEnumerable<DeviceEntry> entries = _lru.Where(e => kind == "all" || e.Kind == kind);
        if (minRssi is { } min)
        {
            entries = entries.Where(e => e.RssiMax >= min);
        }

        if (seenWithinS is { } within)
        {
            entries = entries.Where(e => nowMs - e.LastMs <= within * 1000);
        }

        // OrderBy is stable, like Python's sort: ties keep the LRU order
        var sorted = (sort switch
        {
            "rssi" => entries.OrderBy(e => -e.RssiMax),
            "count" => entries.OrderBy(e => -e.Count),
            _ => entries.OrderBy(e => -e.LastMs),
        }).ToList();
        return (sorted.Take(limit).ToList(), sorted.Count);
    }
}
