// The dissector contract and the registry that selects dissectors.
//
// Design rules (they keep run-time loaded dissectors possible later, see docs/dissectors.md):
//  * a dissector is a stateless object; it gets plain data in (DissectInput) and writes into a FieldTreeBuilder;
//  * it never throws and never reads outside its range - if it does anyway, the pipeline contains the error;
//  * the next layer is chosen through named tables, never by direct calls: LL -> "l2cap" -> "l2cap.cid" -> ATT / SMP ...;
//  * state that depends on earlier frames (connections, handle names, reassembly) is resolved at ingest time and
//    handed to the dissectors inside the LinkAnnotation, so a frame always dissects to the same tree.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// Identity and capabilities of a dissector.
/// </summary>
/// <param name="Id">Stable identifier such as <c>ble.att</c> (used in overrides and error messages).</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">Version of the dissector.</param>
/// <param name="AbiVersion">Version of this contract the dissector was written for.</param>
public sealed record DissectorInfo(string Id, string Name, string Version = "1", int AbiVersion = DissectorInfo.CurrentAbi)
{
    /// <summary>
    /// Version of the dissector contract implemented by this build.
    /// </summary>
    public const int CurrentAbi = 1;
}

/// <summary>
/// What the capture knows about the frame outside its bytes. Plain data, no engine objects.
/// </summary>
/// <param name="Kind">"ble" or "xn".</param>
/// <param name="Direction">"M->S", "S->M" or "" (advertising).</param>
/// <param name="Channel">BLE channel index.</param>
/// <param name="Rssi">Signal strength.</param>
/// <param name="CrcOk">CRC result.</param>
/// <param name="Link">Result of the ingest analysis (null when there was none).</param>
/// <param name="Event">Connection event counter of a data channel packet.</param>
/// <param name="Anchor">True for the first packet of a connection event.</param>
/// <param name="Xn">Decoded XN297L frame (null for BLE frames).</param>
public sealed record DissectContext(string Kind, string Direction, int? Channel, int? Rssi, bool CrcOk, LinkAnnotation? Link,
    int? Event = null, bool Anchor = false, XnInfo? Xn = null);

/// <summary>
/// What the decoder found in an XN297L frame.
/// </summary>
/// <param name="Address">Address in TX_ADDR order (the order the transmitter writes it).</param>
/// <param name="Payload">Payload bytes as written to the transmit FIFO.</param>
/// <param name="CrcRx">CRC found in the frame.</param>
/// <param name="CrcCalc">CRC calculated over address and payload.</param>
public sealed record XnInfo(byte[] Address, byte[] Payload, int CrcRx, int CrcCalc);

/// <summary>
/// The bytes a dissector looks at.
/// </summary>
/// <param name="Buffer">Index of the buffer.</param>
/// <param name="Bytes">The whole buffer.</param>
/// <param name="Offset">First byte of the layer's data.</param>
/// <param name="Length">Number of bytes of the layer's data.</param>
/// <param name="Context">Frame level facts.</param>
public readonly record struct DissectInput(int Buffer, ReadOnlyMemory<byte> Bytes, int Offset, int Length, DissectContext Context)
{
    /// <summary>
    /// The layer's data.
    /// </summary>
    public ReadOnlySpan<byte> Span => Bytes.Span.Slice(Offset, Length);

    /// <summary>
    /// A cursor over the layer's data.
    /// </summary>
    public Cursor Cursor(FieldTreeBuilder tree) => new(Span, Buffer, Offset, tree);
}

/// <summary>
/// Names the layer that continues the dissection.
/// </summary>
/// <param name="Table">Table of the registry (<c>l2cap.cid</c>, <c>att.value</c>, ...).</param>
/// <param name="Key">Key inside the table (a CID, a UUID, ...), compared case-insensitively.</param>
/// <param name="Buffer">Buffer holding the next layer's data.</param>
/// <param name="Offset">First byte of the next layer.</param>
/// <param name="Length">Length of the next layer's data.</param>
/// <param name="Required">True: if no dissector is registered, the bytes are shown as "Undissected data".</param>
public readonly record struct NextLayer(string Table, string Key, int Buffer, int Offset, int Length, bool Required = false);

/// <summary>
/// Outcome of one dissector call.
/// </summary>
/// <param name="Next">The next layer, or null at the top of the chain.</param>
public readonly record struct DissectResult(NextLayer? Next = null)
{
    /// <summary>
    /// The chain ends here.
    /// </summary>
    public static readonly DissectResult Done = default;
}

/// <summary>
/// A protocol dissector.
/// </summary>
public interface IDissector
{
    /// <summary>
    /// Identity of the dissector.
    /// </summary>
    DissectorInfo Info { get; }

    /// <summary>
    /// Adds the fields of <paramref name="input"/> to <paramref name="tree"/>.
    /// </summary>
    DissectResult Dissect(in DissectInput input, FieldTreeBuilder tree);
}

/// <summary>
/// How sure a heuristic dissector is that the data is its protocol.
/// </summary>
public enum Confidence
{
    /// <summary>
    /// Not this protocol.
    /// </summary>
    None,

    /// <summary>
    /// Possibly (shown as inferred).
    /// </summary>
    Weak,

    /// <summary>
    /// Certainly.
    /// </summary>
    Strong,
}

/// <summary>
/// A dissector that can recognise its data without a table key.
/// </summary>
public interface IHeuristicDissector : IDissector
{
    /// <summary>
    /// Judges the data without allocating and without throwing.
    /// </summary>
    Confidence Probe(in DissectInput input);
}

/// <summary>
/// The registration surface a dissector module sees.
/// </summary>
public interface IDissectorRegistrar
{
    /// <summary>
    /// Registers <paramref name="dissector"/> for an exact key of a table.
    /// </summary>
    void Register(string table, string key, IDissector dissector);

    /// <summary>
    /// Registers a heuristic dissector for a table (lower priority numbers are tried first).
    /// </summary>
    void RegisterHeuristic(string table, IHeuristicDissector dissector, int priority = 100);

    /// <summary>
    /// Registers a framer that assembles messages from the values of a characteristic (see <see cref="IValueFramer"/>).
    /// </summary>
    void RegisterFramer(IValueFramer framer);
}

/// <summary>
/// A group of dissectors that registers itself (the built-in vendor project is the first such module).
/// </summary>
public interface IDissectorModule
{
    /// <summary>
    /// Adds the dissectors of the module.
    /// </summary>
    void Register(IDissectorRegistrar registrar);
}

/// <summary>
/// Tables of dissectors. Selection order, first hit wins: user override, exact table key, best heuristic.
/// </summary>
public sealed class DissectorRegistry : IDissectorRegistrar
{
    /// <summary>
    /// Override value that switches decoding off for a key.
    /// </summary>
    public const string None = "none";

    private readonly Dictionary<(string Table, string Key), IDissector> _exact = [];
    private readonly Dictionary<string, List<(int Priority, IHeuristicDissector Dissector)>> _heuristics = [];
    private readonly Dictionary<(string Table, string Key), string> _overrides = [];
    private readonly List<IValueFramer> _framers = [];
    private readonly Dictionary<string, IDissector> _byId = [];

    private static (string, string) K(string table, string key) => (table, key.ToUpperInvariant());

    /// <inheritdoc />
    public void Register(string table, string key, IDissector dissector)
    {
        _exact[K(table, key)] = dissector;
        _byId[dissector.Info.Id] = dissector;
    }

    /// <inheritdoc />
    public void RegisterHeuristic(string table, IHeuristicDissector dissector, int priority = 100)
    {
        if (!_heuristics.TryGetValue(table, out var list))
        {
            _heuristics[table] = list = [];
        }

        list.Add((priority, dissector));
        list.Sort((a, b) => a.Priority.CompareTo(b.Priority)); // stable for equal priorities (List.Sort is not; ids break ties)
        _byId[dissector.Info.Id] = dissector;
    }

    /// <inheritdoc />
    public void RegisterFramer(IValueFramer framer) => _framers.Add(framer);

    /// <summary>
    /// The registered value framers.
    /// </summary>
    public IReadOnlyList<IValueFramer> Framers => _framers;

    /// <summary>
    /// Adds the dissectors of a module.
    /// </summary>
    public void Add(IDissectorModule module) => module.Register(this);

    /// <summary>
    /// Makes <paramref name="table"/>/<paramref name="key"/> use the dissector with id <paramref name="dissectorId"/>, or
    /// <see cref="None"/> to disable decoding there.
    /// </summary>
    public void SetOverride(string table, string key, string dissectorId) => _overrides[K(table, key)] = dissectorId;

    /// <summary>
    /// All registered dissectors.
    /// </summary>
    public IReadOnlyCollection<IDissector> All => _byId.Values;

    /// <summary>
    /// The dissector with the given id, or null.
    /// </summary>
    public IDissector? ById(string id) => _byId.GetValueOrDefault(id);

    /// <summary>
    /// Chooses the dissector for a key (and the data, for heuristics); null if nothing applies.
    /// </summary>
    public Selection? Select(string table, string key, in DissectInput input)
    {
        if (_overrides.TryGetValue(K(table, key), out var id))
        {
            return id == None ? null : _byId.TryGetValue(id, out var forced) ? new Selection(forced, Confidence.Strong) : null;
        }

        if (_exact.TryGetValue(K(table, key), out var exact))
        {
            return new Selection(exact, Confidence.Strong);
        }

        if (!_heuristics.TryGetValue(table, out var list))
        {
            return null;
        }

        Selection? best = null;
        foreach (var (_, dissector) in list)
        {
            var confidence = dissector.Probe(input);
            if (confidence > (best?.Confidence ?? Confidence.None))
            {
                best = new Selection(dissector, confidence); // equal confidence keeps the earlier (lower priority number)
            }
        }

        return best;
    }
}

/// <summary>
/// A chosen dissector and how sure the choice is.
/// </summary>
/// <param name="Dissector">The dissector.</param>
/// <param name="Confidence">Strong for table hits, the probe result for heuristics.</param>
public sealed record Selection(IDissector Dissector, Confidence Confidence);
