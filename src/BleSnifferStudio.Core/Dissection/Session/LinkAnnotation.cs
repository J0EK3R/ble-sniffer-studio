// What the ingest analysis knows about a frame and the later dissection needs: connection, retransmission, reassembly,
// request/response matching and the resolved attribute.
//
// Annotations are created on the reader thread before the frame becomes visible and never change afterwards (except
// the completion state of a shared SduAssembly, which is published with volatile writes). Everything the dissection
// of the frame needs from the connection state at that moment is copied in here, so a frame still dissects correctly
// after the live state moved on or the connection is gone.

using BleSnifferStudio.Model;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Findings about the link layer packet itself.
/// </summary>
[Flags]
public enum LinkFlags
{
    /// <summary>
    /// Nothing to report.
    /// </summary>
    None = 0,

    /// <summary>
    /// Proven repetition of the previous packet of the direction (same SN, nothing missed, the other side did not
    /// acknowledge it): the payload is not analysed again.
    /// </summary>
    Retransmission = 1,

    /// <summary>
    /// Packets were missed around this one, so the retransmission verdict (and reassembly) is not certain.
    /// </summary>
    Uncertain = 2,

    /// <summary>
    /// The payload is encrypted (encryption was started on this connection).
    /// </summary>
    Encrypted = 4,

    /// <summary>
    /// The payload looks encrypted (several L2CAP headers in a row do not make sense) although no start was captured.
    /// </summary>
    ProbablyEncrypted = 8,

    /// <summary>
    /// The CRC is wrong: the content was not used for any state.
    /// </summary>
    BadCrc = 16,

    /// <summary>
    /// The length field does not match the packet.
    /// </summary>
    BadLength = 32,

    /// <summary>
    /// The analysis failed for this frame.
    /// </summary>
    AnalysisError = 64,

    /// <summary>
    /// Same SN as the previous packet of the direction, but packets may have been missed, so it cannot be proven to be
    /// a repetition. The packet is analysed like a new one.
    /// </summary>
    PossibleRetransmission = 128,

    /// <summary>
    /// Same SN and the same payload as the previous packet of the direction, in the same or the next event, with nothing
    /// missed: very probably a repetition (the other side's acknowledgement was lost). Not analysed again, because
    /// appending it to a reassembly would put wrong bytes into the SDU.
    /// </summary>
    LikelyRetransmission = 256,
}

/// <summary>
/// Role of a packet in a fragmented L2CAP SDU.
/// </summary>
public enum FragmentKind
{
    /// <summary>
    /// First fragment of an SDU that continues in later packets.
    /// </summary>
    Start,

    /// <summary>
    /// Fragment inside the SDU.
    /// </summary>
    Middle,

    /// <summary>
    /// Fragment that completes the SDU.
    /// </summary>
    Last,

    /// <summary>
    /// A complete SDU in one packet that abandoned an unfinished SDU before it.
    /// </summary>
    Single,

    /// <summary>
    /// Continuation without a start (the start was missed or the SDU was abandoned).
    /// </summary>
    Orphan,

    /// <summary>
    /// First fragment of an SDU that is too large to be reassembled.
    /// </summary>
    Oversize,

    /// <summary>
    /// Continuation that carries more bytes than the SDU still needs: the SDU is broken.
    /// </summary>
    Overrun,
}

/// <summary>
/// An L2CAP SDU being put together from fragments; shared by all frames of the SDU.
/// </summary>
public sealed class SduAssembly
{
    private int _state; // 0 open, 1 complete, 2 broken
    private int _uncertain; // 1 if a contributing fragment may be a repeated or otherwise doubtful packet
    private Frame? _lastFrame;

    /// <summary>
    /// Creates the assembly for an SDU of <paramref name="total"/> bytes (header included).
    /// </summary>
    public SduAssembly(int total, Frame firstFrame)
    {
        Bytes = new byte[total];
        FirstFrame = firstFrame;
    }

    /// <summary>
    /// The SDU bytes (valid up to <see cref="Filled"/>; all of them once <see cref="IsComplete"/>).
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// Bytes collected so far (analyzer thread only until complete).
    /// </summary>
    public int Filled { get; internal set; }

    /// <summary>
    /// Number of fragments so far (analyzer thread only until complete).
    /// </summary>
    public int Fragments { get; internal set; }

    /// <summary>
    /// The frame that carried the first fragment.
    /// </summary>
    public Frame FirstFrame { get; }

    /// <summary>
    /// The frame that completed the SDU (null until then).
    /// </summary>
    public Frame? CompletedBy => Volatile.Read(ref _lastFrame);

    /// <summary>
    /// True once the SDU is complete (readable from any thread).
    /// </summary>
    public bool IsComplete => Volatile.Read(ref _state) == 1;

    /// <summary>
    /// True if packets were missed so that the SDU can never be completed.
    /// </summary>
    public bool IsBroken => Volatile.Read(ref _state) == 2;

    internal void Complete(Frame last)
    {
        Volatile.Write(ref _lastFrame, last);
        Volatile.Write(ref _state, 1);
    }

    /// <summary>
    /// True if a fragment that went into the SDU is doubtful (for example a repeated packet that could not be proven to be
    /// one): the bytes may be wrong, so nothing is learned from the SDU and it is shown as not certain.
    /// </summary>
    public bool IsUncertain => Volatile.Read(ref _uncertain) == 1;

    internal void MarkUncertain() => Volatile.Write(ref _uncertain, 1);

    internal void Break() => Interlocked.CompareExchange(ref _state, 2, 0);
}

/// <summary>
/// Reassembly facts of one packet.
/// </summary>
/// <param name="Kind">Role of the packet.</param>
/// <param name="Index">1 based number of the fragment within its SDU.</param>
/// <param name="Sdu">The SDU the packet belongs to (null for orphans).</param>
/// <param name="AbandonedPrevious">The packet started a new SDU while an earlier one was unfinished.</param>
public sealed record FragmentInfo(FragmentKind Kind, int Index, SduAssembly? Sdu, bool AbandonedPrevious);

/// <summary>
/// How an attribute was identified.
/// </summary>
public enum AttrQuality
{
    /// <summary>
    /// Learned from a discovery that was captured in this connection.
    /// </summary>
    Discovered,

    /// <summary>
    /// Learned in an earlier connection to the same device in this session.
    /// </summary>
    Cached,

    /// <summary>
    /// Guessed from the traffic pattern.
    /// </summary>
    Inferred,
}

/// <summary>
/// Kind of a GATT attribute.
/// </summary>
public enum AttrKind
{
    /// <summary>
    /// Service declaration.
    /// </summary>
    Service,

    /// <summary>
    /// Characteristic declaration.
    /// </summary>
    CharacteristicDeclaration,

    /// <summary>
    /// Characteristic value.
    /// </summary>
    CharacteristicValue,

    /// <summary>
    /// Descriptor.
    /// </summary>
    Descriptor,

    /// <summary>
    /// Anything else (include declaration, unknown).
    /// </summary>
    Other,
}

/// <summary>
/// A GATT attribute as far as it is known.
/// </summary>
/// <param name="Handle">Attribute handle.</param>
/// <param name="Kind">What the attribute is.</param>
/// <param name="Uuid">Service / characteristic / descriptor UUID (null when only the kind is known).</param>
/// <param name="Properties">Characteristic properties byte (declaration and value).</param>
/// <param name="EndHandle">Last handle of a service, otherwise the handle itself.</param>
/// <param name="ServiceUuid">UUID of the service the attribute lies in (null if unknown).</param>
/// <param name="Quality">How the attribute was identified.</param>
public sealed record AttributeRef(ushort Handle, AttrKind Kind, Uuid? Uuid, byte Properties, ushort EndHandle, Uuid? ServiceUuid, AttrQuality Quality);

/// <summary>
/// An ATT request as remembered for matching its response.
/// </summary>
/// <param name="Opcode">Request opcode.</param>
/// <param name="Handle">Start (or only) handle.</param>
/// <param name="EndHandle">End handle of range requests.</param>
/// <param name="Type">Attribute type of type requests.</param>
/// <param name="ValueUuid">UUID in the value of Find By Type Value requests.</param>
/// <param name="Frame">Frame that carried the request.</param>
/// <param name="Uncertain">Packets were missed after the request: a later response may belong to another request.</param>
public sealed record AttRequest(byte Opcode, ushort Handle, ushort EndHandle, Uuid? Type, Uuid? ValueUuid, Frame Frame, bool Uncertain = false);

/// <summary>
/// ATT knowledge attached to one packet.
/// </summary>
/// <param name="Attribute">The attribute the packet's (first) handle refers to.</param>
/// <param name="Request">For responses: the request they answer.</param>
/// <param name="RequestSeq">Sequence number of that request frame.</param>
/// <param name="Unmatched">A response without a matching open request.</param>
/// <param name="PreviousUnanswered">For requests: the previous request got no response.</param>
/// <param name="MatchUncertain">For responses: the request is the best candidate, but packets were missed in between, so the
/// pairing (and everything derived from it: handle, UUID, device name) is not certain.</param>
/// <param name="Stream">For writes and notifications of a framed characteristic: what the value completed in its stream.</param>
public sealed record AttInfo(AttributeRef? Attribute, AttRequest? Request, long RequestSeq, bool Unmatched, bool PreviousUnanswered,
    bool MatchUncertain = false, StreamInfo? Stream = null);

/// <summary>
/// Result of the ingest analysis of one frame.
/// </summary>
public sealed class LinkAnnotation
{
    /// <summary>
    /// Analysis failed for the frame (shared instance).
    /// </summary>
    public static readonly LinkAnnotation Failed = new(0, LinkFlags.AnalysisError, 0, null, null);

    /// <summary>
    /// Creates an annotation.
    /// </summary>
    public LinkAnnotation(int connectionId, LinkFlags flags, int missedEvents, FragmentInfo? fragment, AttInfo? att)
    {
        ConnectionId = connectionId;
        Flags = flags;
        MissedEvents = missedEvents;
        Fragment = fragment;
        Att = att;
    }

    /// <summary>
    /// Id of the connection (1 and up, 0 = none).
    /// </summary>
    public int ConnectionId { get; }

    /// <summary>
    /// Findings about the packet.
    /// </summary>
    public LinkFlags Flags { get; }

    /// <summary>
    /// Connection events without any captured packet before this frame.
    /// </summary>
    public int MissedEvents { get; }

    /// <summary>
    /// Reassembly facts (null for packets that carry a complete SDU or no data).
    /// </summary>
    public FragmentInfo? Fragment { get; }

    /// <summary>
    /// ATT facts (null if the packet is not an ATT PDU).
    /// </summary>
    public AttInfo? Att { get; }

    /// <summary>
    /// True if the flag is set.
    /// </summary>
    public bool Has(LinkFlags flag) => (Flags & flag) != 0;
}
