// Navigation helpers between the field tree and the byte view (shared by FieldTree, HexView and the pages).

using BleSnifferStudio.Dissection;

namespace BleSnifferStudio.UI.Components;

/// <summary>
/// Finds nodes by byte position and decides how nodes are shown.
/// </summary>
public static class TreeNav
{
    /// <summary>
    /// The innermost node that covers byte <paramref name="index"/> of buffer <paramref name="buffer"/>, or null.
    /// </summary>
    public static FieldNode? Deepest(IEnumerable<FieldNode> nodes, int buffer, int index)
    {
        FieldNode? best = null;
        foreach (var node in nodes)
        {
            if (node.Range is { } range && range.Contains(buffer, index))
            {
                best = node; // an outer node covers the byte; look for a more specific child
            }

            // children of a node without a range can still cover the byte, so always descend
            if (Deepest(node.Children, buffer, index) is { } inner)
            {
                best = inner;
            }
        }

        return best;
    }

    /// <summary>
    /// CSS class that colours a node by its flags (most severe first).
    /// </summary>
    public static string FlagClass(NodeFlags flags) =>
        flags.HasFlag(NodeFlags.Error) ? "f-error"
        : flags.HasFlag(NodeFlags.Malformed) ? "f-malformed"
        : flags.HasFlag(NodeFlags.Truncated) ? "f-truncated"
        : flags.HasFlag(NodeFlags.Warning) ? "f-warning"
        : flags.HasFlag(NodeFlags.Encrypted) ? "f-encrypted"
        : flags.HasFlag(NodeFlags.Inferred) ? "f-inferred"
        : flags.HasFlag(NodeFlags.Generated) ? "f-generated"
        : "";

    /// <summary>
    /// Short text marker for a node's flags (also readable without colours).
    /// </summary>
    public static string FlagMark(NodeFlags flags) =>
        flags.HasFlag(NodeFlags.Error) ? "error"
        : flags.HasFlag(NodeFlags.Malformed) ? "malformed"
        : flags.HasFlag(NodeFlags.Truncated) ? "truncated"
        : flags.HasFlag(NodeFlags.Warning) ? "warning"
        : flags.HasFlag(NodeFlags.Encrypted) ? "encrypted"
        : flags.HasFlag(NodeFlags.Inferred) ? "inferred"
        : "";
}
