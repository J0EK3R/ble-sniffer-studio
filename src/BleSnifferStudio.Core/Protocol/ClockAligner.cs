// Maps the free running clock of one dongle onto the host clock for the multi dongle mode.
//
// Every dongle has its own 1 MHz counter (about +-40 ppm crystal tolerance) and nothing synchronises them. The host arrival
// time of a line is the true time plus the USB / scheduling latency, which is never negative: the line with the smallest
// (arrival - device time) in a window is the one with the least latency. The aligner keeps that minimum over the last 10 s
// (one bucket per second), and moves its offset towards it by at most 1 ms per second, so the mapped time never jumps and
// never runs backwards. Result: all dongles agree with each other within the USB jitter (a few ms) instead of the error of
// their first packet plus the drift of the crystals.

namespace BleSnifferStudio.Protocol;

/// <summary>
/// Device time to host time mapping with drift tracking.
/// </summary>
public sealed class ClockAligner
{
    /// <summary>
    /// Length of the window the minimum latency is taken over, in one second buckets.
    /// </summary>
    public const int WindowSeconds = 10;

    /// <summary>
    /// Largest change of the offset per second of device time, in microseconds.
    /// </summary>
    public const long SlewUsPerSecond = 1000;

    private readonly long[] _minimum = new long[WindowSeconds];
    private readonly long[] _bucketSecond = new long[WindowSeconds];
    private bool _started;
    private long _offset; // host time = device time + offset
    private long _lastDev;
    private long _lastTs;

    /// <summary>
    /// True when the offset the line implies differs from the current one by more than <paramref name="limitUs"/>: the device clock
    /// was restarted or jumped, the caller re-anchors.
    /// </summary>
    public bool Jumped(long devUs, long rxUs, long limitUs) => _started && Math.Abs((rxUs - devUs) - _offset) > limitUs;

    /// <summary>
    /// Forgets everything (the device clock restarted).
    /// </summary>
    public void Reset() => _started = false;

    /// <summary>
    /// Host time (UTC epoch microseconds) of a line with the unwrapped device time <paramref name="devUs"/> that arrived at <paramref name="rxUs"/>.
    /// </summary>
    public long Map(long devUs, long rxUs)
    {
        var sample = rxUs - devUs;
        if (!_started)
        {
            _started = true;
            Array.Fill(_bucketSecond, long.MinValue);
            _offset = sample;
            _lastDev = devUs;
            _lastTs = long.MinValue;
        }

        Record(devUs, sample);
        var dtUs = Math.Max(0, devUs - _lastDev);
        _lastDev = devUs;
        var maxStep = dtUs * SlewUsPerSecond / 1_000_000;
        _offset += Math.Clamp(Target() - _offset, -maxStep, maxStep);
        _lastTs = Math.Max(_lastTs, devUs + _offset); // never backwards
        return _lastTs;
    }

    /// <summary>
    /// Device time that belongs to the host time <paramref name="rxUs"/> (0 before the first line).
    /// </summary>
    public long DeviceTime(long rxUs) => _started ? rxUs - _offset : 0;

    // Keeps the smallest sample of each second of device time.
    private void Record(long devUs, long sample)
    {
        var second = devUs / 1_000_000;
        var slot = (int)(((second % WindowSeconds) + WindowSeconds) % WindowSeconds);
        if (_bucketSecond[slot] != second)
        {
            (_bucketSecond[slot], _minimum[slot]) = (second, sample);
        }
        else if (sample < _minimum[slot])
        {
            _minimum[slot] = sample;
        }
    }

    // Smallest sample of the buckets that still lie inside the window.
    private long Target()
    {
        var newest = _lastDev / 1_000_000;
        var best = long.MaxValue;
        for (var i = 0; i < WindowSeconds; i++)
        {
            if (_bucketSecond[i] != long.MinValue && newest - _bucketSecond[i] < WindowSeconds)
            {
                best = Math.Min(best, _minimum[i]);
            }
        }

        return best;
    }
}
