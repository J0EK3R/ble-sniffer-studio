// Small helpers of the publisher: token bucket, LRU table and the advertising de-duplicator.

using System.Text;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Token bucket: <c>rate</c> tokens per second, at most <c>burst</c> stored.
/// </summary>
public sealed class TokenBucket
{
    private readonly double _rate;
    private readonly double _burst;
    private readonly IClock _clock;
    private double _tokens;
    private long _lastUs;

    /// <summary>
    /// Creates a full bucket.
    /// </summary>
    public TokenBucket(double rate, double burst, IClock clock)
    {
        (_rate, _burst, _clock) = (rate, burst, clock);
        (_tokens, _lastUs) = (burst, clock.NowUs());
    }

    /// <summary>
    /// Takes one token if available.
    /// </summary>
    public bool Allow()
    {
        var now = _clock.NowUs();
        _tokens = Math.Min(_burst, _tokens + (now - _lastUs) / 1e6 * _rate);
        _lastUs = now;
        if (_tokens < 1)
        {
            return false;
        }

        _tokens -= 1;
        return true;
    }
}

/// <summary>
/// Dictionary with least-recently-used eviction.
/// </summary>
public sealed class LruTable<TValue>(int capacity)
{
    private readonly Dictionary<string, LinkedListNode<(string Key, TValue Value)>> _map = [];
    private readonly LinkedList<(string Key, TValue Value)> _order = new();

    /// <summary>
    /// Number of entries.
    /// </summary>
    public int Count => _map.Count;

    /// <summary>
    /// Looks the key up and marks it as most recently used.
    /// </summary>
    public bool TryGet(string key, out TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddLast(node);
            value = node.Value.Value;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>
    /// Inserts or replaces a value (most recently used); evicts the oldest entry beyond the capacity.
    /// </summary>
    public void Set(string key, TValue value)
    {
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
        }

        _map[key] = _order.AddLast((key, value));
        while (_map.Count > capacity)
        {
            _map.Remove(_order.First!.Value.Key);
            _order.RemoveFirst();
        }
    }
}

/// <summary>
/// Suppresses identical advertising frames of one advertiser within a time window.
/// </summary>
public sealed class Dedupe(int windowMs, IClock clock, int capacity = MqttPublisher.TableMax)
{
    private readonly LruTable<long> _seen = new(capacity);

    /// <summary>
    /// True if the same advertiser sent identical bytes less than the window ago; records the frame otherwise.
    /// Data channel and XN297L frames are never duplicates.
    /// </summary>
    public bool IsDuplicate(Frame frame)
    {
        if (frame.Kind != FrameKinds.Ble || frame.Decoded.Str("adv") is not { } adv || frame.Decoded.Str("pdu") == "DATA")
        {
            return false;
        }

        var key = $"{adv}|{frame.Decoded.Int("tx")}|{Convert.ToHexString(frame.Pdu)}";
        var nowUs = clock.NowUs();
        var duplicate = _seen.TryGet(key, out var last) && nowUs - last < windowMs * 1000L;
        if (!duplicate)
        {
            _seen.Set(key, nowUs);
        }

        return duplicate;
    }
}
