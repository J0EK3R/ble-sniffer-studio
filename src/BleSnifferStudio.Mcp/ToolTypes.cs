// Types of the MCP tool layer: tool definitions, errors, limits and the context handed to handlers.

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;

namespace BleSnifferStudio.Mcp;

/// <summary>
/// A tool failed for a reason the caller can act on; becomes a result with <c>isError: true</c>.
/// </summary>
public sealed class ToolException(string message, string? hint = null) : Exception(message)
{
    /// <summary>
    /// Optional advice for the caller.
    /// </summary>
    public string? Hint { get; } = hint;
}

/// <summary>
/// Server side limits (configurable).
/// </summary>
/// <param name="MaxResponseChars">Hard cap of one tool answer.</param>
/// <param name="MaxWaitS">Upper limit of wait_for.</param>
public sealed record Limits(int MaxResponseChars = 30000, double MaxWaitS = 120);

/// <summary>
/// What tool handlers need: the engine, the limits and an optional provider of the MQTT state.
/// </summary>
/// <param name="Engine">The capture engine.</param>
/// <param name="Limits">Answer size and wait limits.</param>
/// <param name="MqttStatus">Describes the MQTT publisher for the status tool (null, or a provider that returns null = MQTT is off).</param>
public sealed record ToolContext(ISnifferEngine Engine, Limits Limits, Func<JsonNode?>? MqttStatus = null);

/// <summary>
/// One MCP tool: name, description, input schema and the handler.
/// </summary>
/// <param name="Name">Tool name.</param>
/// <param name="Description">Description shown to the model.</param>
/// <param name="Schema">JSON schema of the arguments (additionalProperties is always false).</param>
/// <param name="Handler">Runs the tool with validated arguments and returns the answer object.</param>
public sealed record ToolDefinition(string Name, string Description, JsonObject Schema,
    Func<ToolContext, JsonObject, CancellationToken, Task<JsonNode>> Handler)
{
    /// <summary>
    /// Entry of <c>tools/list</c>.
    /// </summary>
    public JsonObject ToJson() => new() { ["name"] = Name, ["description"] = Description, ["inputSchema"] = Schema.DeepClone() };
}

/// <summary>
/// Notification about a finished tool call (for the activity view of the UI).
/// </summary>
/// <param name="Tool">Tool name.</param>
/// <param name="DurationMs">Time taken.</param>
/// <param name="IsError">True if the call produced an error result.</param>
/// <param name="AtUtc">Completion time.</param>
public sealed record ToolCallRecord(string Tool, long DurationMs, bool IsError, DateTimeOffset AtUtc);
