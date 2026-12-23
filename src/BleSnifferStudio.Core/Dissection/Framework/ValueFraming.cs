// Framing of value streams: some GATT characteristics carry messages that are split over several writes or
// notifications (for example a text protocol on 20 byte writes). A framer turns the stream of values of one
// characteristic of one connection into whole messages.
//
// Framers are stateful and therefore run at ingest time (LinkAnalyzer), in capture order, never in the lazy dissection.
// The result for a frame is stored in the LinkAnnotation, so a tree can still be rebuilt at any time. The analyzer owns
// one framer instance per connection and characteristic handle, drops it with the connection and resets it after every
// gap or doubtful packet, so a message is never stitched together from data that may be missing or repeated.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// A message that a value completed.
/// </summary>
/// <param name="Bytes">The whole message.</param>
/// <param name="Parts">Number of values (writes) that contributed to it.</param>
/// <param name="Uncertain">True when one of the contributing values was doubtful (gap, possible repetition).</param>
public sealed record StreamMessage(byte[] Bytes, int Parts, bool Uncertain);

/// <summary>
/// What feeding one value to a framer produced.
/// </summary>
/// <param name="Messages">Messages that this value completed (may be several, or none).</param>
/// <param name="Buffered">Bytes of an unfinished message that are waiting for more values.</param>
/// <param name="Discarded">Bytes of this value that were not part of any message (resynchronisation).</param>
/// <param name="Restarted">The framer was reset before this value (gap or doubt): an earlier partial message was dropped.</param>
public sealed record StreamInfo(IReadOnlyList<StreamMessage> Messages, int Buffered, int Discarded, bool Restarted);

/// <summary>
/// Framing state of one stream (one characteristic of one connection). Not thread safe; the analyzer calls it under its lock.
/// </summary>
public interface IStreamFramer
{
    /// <summary>
    /// Feeds the next value. With <paramref name="doubtful"/> the value may be a repetition or follow a gap: the framer
    /// drops what it has buffered and marks every message that this value contributes to as uncertain.
    /// </summary>
    StreamInfo Feed(ReadOnlySpan<byte> value, bool doubtful);

    /// <summary>
    /// Forgets the buffered partial message.
    /// </summary>
    void Reset();
}

/// <summary>
/// Chooses and creates framers by characteristic UUID.
/// </summary>
public interface IValueFramer
{
    /// <summary>
    /// True when the characteristic carries a stream this framer understands.
    /// </summary>
    bool Accepts(Uuid characteristic);

    /// <summary>
    /// Creates the state of a new stream of the given characteristic.
    /// </summary>
    IStreamFramer Create(Uuid characteristic);
}
