// JSON helpers: compact text output with the same shape the Python bridge produced.

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BleSnifferStudio.Model;

/// <summary>
/// Compact JSON serialisation shared by MCP answers, MQTT payloads and the frame model.
/// </summary>
public static class Json
{
    // Compact, non-ASCII characters and characters like > and & are written unescaped (deviation D4).
    private static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Serialises a node as compact JSON text.
    /// </summary>
    public static string Dumps(JsonNode? node) => node is null ? "null" : node.ToJsonString(Compact);

    /// <summary>
    /// Converts a plain value (string, number, bool, null, dictionary, list) into a JSON node.
    /// </summary>
    public static JsonNode? FromObject(object? value) => value switch
    {
        null => null,
        JsonNode n => n.DeepClone(),
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        IEnumerable<KeyValuePair<string, object>> pairs => ToObject(pairs),
        IEnumerable<object> items => new JsonArray(items.Select(FromObject).ToArray()),
        _ => throw new ArgumentException($"cannot convert {value.GetType().Name} to JSON"),
    };

    /// <summary>
    /// Converts an ordered key/value sequence into a JSON object, keeping the order.
    /// </summary>
    public static JsonObject ToObject(IEnumerable<KeyValuePair<string, object>> pairs)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in pairs)
        {
            obj[key] = FromObject(value);
        }

        return obj;
    }

    /// <summary>
    /// Numeric value of a JSON number node, independent of how the node stores it (CLR int or parsed text).
    /// </summary>
    public static double AsDouble(JsonNode node) =>
        double.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Integer value of a JSON integer node (see <see cref="AsDouble"/> for the storage independence).
    /// </summary>
    public static long AsLong(JsonNode node) =>
        long.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses JSON text into a node, or returns null for text that is not valid JSON.
    /// </summary>
    public static JsonNode? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
