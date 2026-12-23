// Builder of field trees with budgets and invariants.
//
// Dissectors add nodes through this class only. It enforces the limits that make the output of a dissector bounded
// no matter what the input looks like (node count, depth, text size) and the invariant that every range lies inside
// its buffer. In strict mode (tests) a violated invariant throws; otherwise the range is clamped.

namespace BleSnifferStudio.Dissection;

/// <summary>
/// A buffer other than the captured frame, named by the dissector that derived it (e.g. a reassembled SDU).
/// </summary>
/// <param name="Name">Display name.</param>
/// <param name="Bytes">The bytes.</param>
public sealed record DerivedBuffer(string Name, byte[] Bytes);

/// <summary>
/// Limits of one dissection result.
/// </summary>
/// <param name="MaxNodes">Maximum number of nodes.</param>
/// <param name="MaxDepth">Maximum nesting depth.</param>
/// <param name="MaxTextChars">Maximum total length of labels and displays.</param>
public sealed record Budget(int MaxNodes = 1500, int MaxDepth = 12, int MaxTextChars = 4096)
{
    /// <summary>
    /// The default limits.
    /// </summary>
    public static readonly Budget Default = new();
}

/// <summary>
/// Collects the nodes a dissector produces.
/// </summary>
public sealed class FieldTreeBuilder
{
    private sealed class Open
    {
        public required string Label { get; init; }
        public string? Abbrev { get; init; }
        public FieldValue Value { get; init; }
        public string? Display { get; init; }
        public ByteRange? Range { get; init; }
        public NodeFlags Flags { get; set; }
        public bool Dropped { get; init; }
        public List<FieldNode> Children { get; } = [];
    }

    private readonly Budget _budget;
    private readonly List<DerivedBuffer> _derived = [];
    private readonly List<int> _bufferLengths;
    private readonly Stack<Open> _stack = new();
    private readonly List<FieldNode> _roots = [];
    private readonly List<string> _protocols = [];
    private int _nodes;
    private int _text;

    /// <summary>
    /// Creates a builder for a frame whose captured bytes have <paramref name="frameLength"/> bytes.
    /// </summary>
    public FieldTreeBuilder(int frameLength, Budget? budget = null, bool strict = false)
    {
        _budget = budget ?? Budget.Default;
        _bufferLengths = [frameLength];
        Strict = strict;
    }

    /// <summary>
    /// True: a violated invariant throws instead of being repaired (used by tests).
    /// </summary>
    public bool Strict { get; }

    /// <summary>
    /// One line summary of the frame; later (higher layer) calls replace earlier ones.
    /// </summary>
    public string Summary { get; private set; } = "";

    /// <summary>
    /// True once the budget stopped the output.
    /// </summary>
    public bool Limited { get; private set; }

    /// <summary>
    /// Union of the flags of all nodes added so far.
    /// </summary>
    public NodeFlags AllFlags { get; private set; }

    /// <summary>
    /// Number of nodes added so far.
    /// </summary>
    public int NodeCount => _nodes;

    /// <summary>
    /// Replaces the summary line.
    /// </summary>
    public void SetSummary(string summary) => Summary = summary;

    /// <summary>
    /// Bytes of a derived buffer (index 1 and up).
    /// </summary>
    public ReadOnlyMemory<byte> BufferBytes(int index) => _derived[index - 1].Bytes;

    /// <summary>
    /// Registers a derived buffer and returns its index (1 and up).
    /// </summary>
    public int AddBuffer(string name, byte[] bytes)
    {
        _derived.Add(new DerivedBuffer(name, bytes));
        _bufferLengths.Add(bytes.Length);
        return _derived.Count;
    }

    /// <summary>
    /// Notes that a protocol layer took part (the last one added is the top most layer).
    /// </summary>
    public void AddProtocol(string abbrev) => _protocols.Add(abbrev);

    /// <summary>
    /// The protocol layers noted so far, lowest first.
    /// </summary>
    public IReadOnlyList<string> Protocols => _protocols;

    /// <summary>
    /// Adds a leaf node.
    /// </summary>
    public void Add(string label, string? abbrev = null, FieldValue value = default, string? display = null, ByteRange? range = null,
        int mask = 0, NodeFlags flags = NodeFlags.None)
    {
        if (!Admit(label, display))
        {
            return;
        }

        Attach(new FieldNode(label, abbrev, value, display, Check(range), mask, flags, []), flags);
    }

    /// <summary>
    /// Opens a node with children; close it with <see cref="End"/>.
    /// </summary>
    public void Begin(string label, string? abbrev = null, FieldValue value = default, string? display = null, ByteRange? range = null,
        NodeFlags flags = NodeFlags.None)
    {
        if (_stack.Count + 1 > _budget.MaxDepth && !Limited)
        {
            Limit("nesting too deep");
        }

        if (Limited || !Admit(label, display))
        {
            _stack.Push(new Open { Label = label, Dropped = true }); // keeps Begin / End balanced; children go nowhere
            return;
        }

        _stack.Push(new Open { Label = label, Abbrev = abbrev, Value = value, Display = display, Range = Check(range), Flags = flags });
    }

    /// <summary>
    /// Closes the node opened last.
    /// </summary>
    public void End()
    {
        if (_stack.Count == 0)
        {
            throw new InvalidOperationException("End without Begin");
        }

        var open = _stack.Pop();
        if (open.Dropped)
        {
            return;
        }

        var node = new FieldNode(open.Label, open.Abbrev, open.Value, open.Display, open.Range, 0, open.Flags, open.Children);
        Attach(node, open.Flags);
    }

    /// <summary>
    /// Adds a node that marks a format violation (and optionally the bytes that could not be read).
    /// </summary>
    public void Malformed(string reason, ByteRange? range = null) =>
        Add(reason, "_ws.malformed", default, null, range, 0, NodeFlags.Malformed);

    /// <summary>
    /// Adds a node that marks missing bytes.
    /// </summary>
    public void Truncated(string reason, ByteRange? range = null) =>
        Add(reason, "_ws.truncated", default, null, range, 0, NodeFlags.Truncated);

    /// <summary>
    /// Adds a remark (expert info) with the given severity flag.
    /// </summary>
    public void Note(string text, NodeFlags severity = NodeFlags.Info) => Add(text, "_ws.expert", default, null, null, 0, severity);

    /// <summary>
    /// Builds the result. Open nodes are closed first.
    /// </summary>
    public DissectedFrame Build(byte[] data, long seq)
    {
        while (_stack.Count > 0)
        {
            End();
        }

        return new DissectedFrame(seq, data, _derived, _roots, Summary, _protocols.Count > 0 ? _protocols[^1] : "", AllFlags, _nodes, Limited);
    }

    // Counts the node against the budget; false when it must be dropped.
    private bool Admit(string label, string? display)
    {
        if (Limited)
        {
            return false;
        }

        _text += label.Length + (display?.Length ?? 0);
        if (_nodes + 1 > _budget.MaxNodes - 1 || _text > _budget.MaxTextChars)
        {
            Limit("output limited");
            return false;
        }

        _nodes++;
        return true;
    }

    private void Limit(string why)
    {
        Limited = true;
        var node = new FieldNode(why, "_ws.limit", default, null, null, 0, NodeFlags.Warning | NodeFlags.Truncated, []);
        AllFlags |= node.Flags;
        (_stack.Count > 0 ? _stack.Peek().Children : _roots).Add(node);
    }

    // Puts a finished node below the open parent (or at the top).
    private void Attach(FieldNode node, NodeFlags flags)
    {
        AllFlags |= flags & ~NodeFlags.Generated; // derived nodes are not a remark about the frame
        (_stack.Count > 0 ? _stack.Peek().Children : _roots).Add(node);
        if (_stack.Count > 0 && (flags & (NodeFlags.Malformed | NodeFlags.Truncated | NodeFlags.Error)) != 0)
        {
            _stack.Peek().Flags |= flags & ~NodeFlags.Error; // problems show up on the collapsed parent too
        }
    }

    // Validates a range against its buffer.
    private ByteRange? Check(ByteRange? range)
    {
        if (range is not { } r)
        {
            return null;
        }

        var ok = r.Buffer >= 0 && r.Buffer < _bufferLengths.Count && r.Offset >= 0 && r.Length >= 0 && r.End <= _bufferLengths[r.Buffer];
        if (ok)
        {
            if (Strict && _stack.Count > 0 && _stack.Peek().Range is { } parent && parent.Buffer == r.Buffer && !parent.Contains(r)
                && (_stack.Peek().Flags & NodeFlags.Generated) == 0)
            {
                throw new InvalidOperationException($"range {r} is outside its parent {parent}");
            }

            return r;
        }

        if (Strict)
        {
            throw new InvalidOperationException($"range {r} is outside buffer {r.Buffer}");
        }

        if (r.Buffer < 0 || r.Buffer >= _bufferLengths.Count)
        {
            return null;
        }

        var offset = Math.Clamp(r.Offset, 0, _bufferLengths[r.Buffer]);
        return new ByteRange(r.Buffer, offset, Math.Clamp(r.Length, 0, _bufferLengths[r.Buffer] - offset));
    }
}

/// <summary>
/// The result of dissecting one frame: the buffers, the field tree and a one line summary.
/// </summary>
public sealed class DissectedFrame
{
    /// <summary>
    /// Creates the result (see <see cref="FieldTreeBuilder.Build"/>).
    /// </summary>
    public DissectedFrame(long seq, byte[] data, IReadOnlyList<DerivedBuffer> buffers, IReadOnlyList<FieldNode> roots, string summary,
        string protocol, NodeFlags flags, int nodeCount, bool limited)
    {
        Seq = seq;
        Data = data;
        Buffers = buffers;
        Roots = roots;
        Summary = summary;
        Protocol = protocol;
        Flags = flags;
        NodeCount = nodeCount;
        Limited = limited;
    }

    /// <summary>
    /// Sequence number of the frame (0 for ad hoc dissections).
    /// </summary>
    public long Seq { get; }

    /// <summary>
    /// Id of the dongle that captured the frame (several dongles only; null otherwise). The field <c>frame.dongle</c> of the display filter.
    /// </summary>
    public string? Dongle { get; set; }

    /// <summary>
    /// Buffer 0: the captured bytes.
    /// </summary>
    public byte[] Data { get; }

    /// <summary>
    /// Derived buffers (buffer 1 and up).
    /// </summary>
    public IReadOnlyList<DerivedBuffer> Buffers { get; }

    /// <summary>
    /// Top level nodes.
    /// </summary>
    public IReadOnlyList<FieldNode> Roots { get; }

    /// <summary>
    /// One line summary for the packet list.
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// Abbreviation of the top most protocol layer (<c>att</c>, <c>ll</c>, ...).
    /// </summary>
    public string Protocol { get; }

    /// <summary>
    /// Union of all node flags.
    /// </summary>
    public NodeFlags Flags { get; }

    /// <summary>
    /// Number of nodes in the tree.
    /// </summary>
    public int NodeCount { get; }

    /// <summary>
    /// True if the budget cut the tree short.
    /// </summary>
    public bool Limited { get; }

    /// <summary>
    /// Bytes of a buffer (0 = captured frame).
    /// </summary>
    public ReadOnlyMemory<byte> Buffer(int index) => index == 0 ? Data : Buffers[index - 1].Bytes;
}
