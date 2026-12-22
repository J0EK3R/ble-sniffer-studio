// Bounded frame store with monotonic sequence numbers (port of ringbuffer.py).
//
// seq starts at 1 and never decreases or resets while the process lives (not even on Clear), so a client can
// remember the last seq and later ask for everything newer. Not thread safe on its own: the engine guards it.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Storage;

/// <summary>
/// Ring buffer of frames; the oldest frames are overwritten when it is full.
/// </summary>
public sealed class FrameBuffer
{
    /// <summary>
    /// Smallest allowed capacity.
    /// </summary>
    public const int CapacityMin = 100;

    /// <summary>
    /// Largest allowed capacity.
    /// </summary>
    public const int CapacityMax = 1_000_000;

    private readonly Frame?[] _items;
    private int _start; // index of the oldest frame
    private long _clearedUpTo; // frames up to this seq were dropped on purpose by Clear

    /// <summary>
    /// Creates a buffer holding at most <paramref name="capacity"/> frames.
    /// </summary>
    public FrameBuffer(int capacity = 20000)
    {
        if (capacity is < CapacityMin or > CapacityMax)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), $"buffer capacity must be {CapacityMin}..{CapacityMax} frames");
        }

        _items = new Frame?[capacity];
    }

    /// <summary>
    /// Maximum number of frames.
    /// </summary>
    public int Capacity => _items.Length;

    /// <summary>
    /// Number of stored frames.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Sequence number of the newest frame ever appended (0 before the first).
    /// </summary>
    public long LastSeq { get; private set; }

    /// <summary>
    /// Sequence number of the oldest stored frame (<c>LastSeq + 1</c> when empty).
    /// </summary>
    public long OldestSeq => Count > 0 ? _items[_start]!.Seq : LastSeq + 1;

    /// <summary>
    /// Stores <paramref name="frame"/>, assigns and returns its sequence number.
    /// </summary>
    public long Append(Frame frame)
    {
        LastSeq++;
        frame.Seq = LastSeq;
        if (Count == _items.Length)
        {
            _items[_start] = frame; // overwrite the oldest
            _start = (_start + 1) % _items.Length;
        }
        else
        {
            _items[(_start + Count) % _items.Length] = frame;
            Count++;
        }

        return frame.Seq;
    }

    /// <summary>
    /// Frames with a sequence number greater than <paramref name="seq"/> (at most <paramref name="limit"/>), oldest first.
    /// </summary>
    public List<Frame> Since(long seq, int? limit = null)
    {
        var result = new List<Frame>();
        if (Count == 0)
        {
            return result;
        }

        // sequence numbers are contiguous, so the position follows from the oldest one
        var offset = (int)Math.Clamp(seq + 1 - OldestSeq, 0, Count);
        var take = Math.Min(Count - offset, limit ?? int.MaxValue);
        for (var i = 0; i < take; i++)
        {
            result.Add(_items[(_start + offset + i) % _items.Length]!);
        }

        return result;
    }

    /// <summary>
    /// The frame with the given sequence number, or null if it is not (or no longer) stored.
    /// </summary>
    public Frame? Get(long seq)
    {
        var offset = seq - OldestSeq;
        return offset < 0 || offset >= Count ? null : _items[(_start + (int)offset) % _items.Length];
    }

    /// <summary>
    /// True if frames after <paramref name="sinceSeq"/> were lost by being overwritten. Frames removed on purpose
    /// by <see cref="Clear"/> are not a gap.
    /// </summary>
    public bool HasGap(long sinceSeq) => Math.Max(sinceSeq, _clearedUpTo) + 1 < OldestSeq;

    /// <summary>
    /// The newest <paramref name="limit"/> frames, oldest first.
    /// </summary>
    public List<Frame> Latest(int limit) => Since(LastSeq - Math.Min(limit, Count));

    /// <summary>
    /// Drops all frames; the sequence numbering continues.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_items);
        _start = 0;
        Count = 0;
        _clearedUpTo = LastSeq;
    }
}
