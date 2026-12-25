// What the token card shows for the "Show QR code" button and the claude command: the chosen MCP address and the payload.

namespace BleSnifferStudio.UI;

/// <summary>
/// Whether a QR code can be offered and why not.
/// </summary>
public enum McpAccessState
{
    /// <summary>The host cannot tell (no token, authentication off, or a fake in a test).</summary>
    NotAvailable,

    /// <summary>MCP is off or no listener is bound.</summary>
    NoListener,

    /// <summary>The listener accepts connections from this PC only.</summary>
    LoopbackOnly,

    /// <summary>The listener is open to the network but this PC has no usable address.</summary>
    NoAddress,

    /// <summary>Address and payload are known.</summary>
    Ready,
}

/// <summary>
/// The MCP access of this computer as the host chose it. A class and not a record so that <see cref="ToString"/> can hide
/// the payload, which contains the token.
/// </summary>
/// <param name="State">Whether a code can be shown.</param>
/// <param name="Url">The MCP URL (no token): the LAN address when <see cref="McpAccessState.Ready"/>, the loopback
/// address when <see cref="McpAccessState.LoopbackOnly"/>, else null.</param>
/// <param name="Others">Further addresses of this PC (host only, no token), for the caption.</param>
/// <param name="Payload">The Claude <c>mcpServers</c> JSON including the token; only when ready.</param>
public sealed class McpAccessView(McpAccessState State, string? Url = null, IReadOnlyList<string>? Others = null, string? Payload = null)
{
    /// <summary>The "not available" answer.</summary>
    public static McpAccessView None { get; } = new(McpAccessState.NotAvailable);

    /// <summary>Whether a code can be shown.</summary>
    public McpAccessState State { get; } = State;

    /// <summary>The MCP URL without token.</summary>
    public string? Url { get; } = Url;

    /// <summary>Other addresses of this PC.</summary>
    public IReadOnlyList<string> Others { get; } = Others ?? [];

    /// <summary>The JSON with the token (ready state only).</summary>
    public string? Payload { get; } = Payload;

    /// <inheritdoc />
    public override string ToString() => "McpAccessView(redacted)";
}
