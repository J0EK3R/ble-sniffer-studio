// Recognises the same over-the-air frame heard by two different dongles.
//
// Key: frame kind, channel and a hash of all captured bytes (BLE: access address, header, payload and CRC; XN297L: the
// bytes on air). A frame is a duplicate when the same key was accepted from a DIFFERENT dongle at most the window earlier,
// measured in HOST ARRIVAL time (not in the mapped device time, so the clock alignment of the dongles cannot matter). The
// same dongle never produces a duplicate: a second transmission of the same bytes is a real second packet (a retransmission
// is a whole connection interval later, the shortest being 7.5 ms, and the shortest advertising interval is 20 ms, both
// longer than the default 5 ms window).
//
// The table is a small LRU (1024 keys) with its own lock; it is never held together with the engine's data gate.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Engine;

/// <summary>
/// Duplicate detector of the multi dongle engine.
/// </summary>
public sealed class FrameDeduper(int windowMs)
{
    private const int Capacity = 1024;

    private readonly object _lock = new();
    private readonly Dictionary<ulong, (string Dongle, long RxUs)> _table = [];
    private readonly Queue<(ulong Key, long RxUs)> _order = new();
    private readonly long _windowUs = windowMs * 1000L;

    /// <summary>
    /// True when <paramref name="frame"/>, received from <paramref name="dongle"/> at host time <paramref name="rxUs"/>, repeats a
    /// frame another dongle delivered inside the window. Otherwise the frame becomes the reference for later copies.
    /// </summary>
    public bool IsDuplicate(string dongle, Frame frame, long rxUs)
    {
        if (_windowUs <= 0 || frame.Data.Length == 0)
        {
            return false;
        }

        var key = KeyOf(frame);
        lock (_lock)
        {
            if (_table.TryGetValue(key, out var seen) && seen.Dongle != dongle && Math.Abs(rxUs - seen.RxUs) <= _windowUs)
            {
                return true; // the first copy stays the reference
            }

            _table[key] = (dongle, rxUs);
            _order.Enqueue((key, rxUs));
            while (_order.Count > Capacity)
            {
                var (oldKey, oldUs) = _order.Dequeue();
                if (_table.TryGetValue(oldKey, out var entry) && entry.RxUs == oldUs)
                {
                    _table.Remove(oldKey); // only when no newer sighting replaced it
                }
            }

            return false;
        }
    }

    /// <summary>
    /// True for the frames that can be compared: BLE packets with a good CRC and XN297L packets (events and markers describe one
    /// dongle's own state and are never duplicates).
    /// </summary>
    public static bool Applies(Frame frame) => (frame.Kind == FrameKinds.Ble && frame.CrcOk == true) || frame.Kind == FrameKinds.Xn;

    // FNV-1a over kind, channel and the captured bytes.
    private static ulong KeyOf(Frame frame)
    {
        var hash = 14695981039346656037UL;
        void Mix(byte b) => hash = (hash ^ b) * 1099511628211UL;
        Mix(frame.Kind == FrameKinds.Ble ? (byte)1 : (byte)2);
        Mix((byte)(frame.Channel ?? 255));
        foreach (var b in frame.Data)
        {
            Mix(b);
        }

        return hash;
    }
}
