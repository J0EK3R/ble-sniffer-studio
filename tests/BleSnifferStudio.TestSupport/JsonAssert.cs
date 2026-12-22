// Structural JSON comparison for tests: same keys in the same order, numbers compared by value, not by text.

using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace BleSnifferStudio.TestSupport;

/// <summary>
/// Assertion helpers for JSON values.
/// </summary>
public static class JsonAssert
{
    /// <summary>
    /// Asserts that two JSON values are equal; objects must also list their keys in the same order.
    /// </summary>
    public static void Equal(JsonNode? expected, JsonNode? actual, string path = "$")
    {
        switch (expected)
        {
            case null:
                Assert.True(actual is null, $"{path}: expected null but was {actual?.ToJsonString()}");
                return;
            case JsonObject eo:
                var ao = Assert.IsType<JsonObject>(actual, exactMatch: false);
                Assert.True(eo.Select(p => p.Key).SequenceEqual(ao.Select(p => p.Key)),
                    $"{path}: keys differ: expected [{string.Join(",", eo.Select(p => p.Key))}] actual [{string.Join(",", ao.Select(p => p.Key))}]");
                foreach (var (key, value) in eo)
                {
                    Equal(value, ao[key], $"{path}.{key}");
                }

                return;
            case JsonArray ea:
                var aa = Assert.IsType<JsonArray>(actual, exactMatch: false);
                Assert.True(ea.Count == aa.Count, $"{path}: array length {ea.Count} expected, was {aa.Count}");
                for (var i = 0; i < ea.Count; i++)
                {
                    Equal(ea[i], aa[i], $"{path}[{i}]");
                }

                return;
            case JsonValue ev when ev.GetValueKind() == JsonValueKind.Number:
                Assert.True(actual is JsonValue av && av.GetValueKind() == JsonValueKind.Number, $"{path}: number expected, was {actual?.ToJsonString()}");
                Assert.True(BleSnifferStudio.Model.Json.AsDouble(ev) == BleSnifferStudio.Model.Json.AsDouble(actual!), $"{path}: {ev.ToJsonString()} expected, was {actual!.ToJsonString()}");
                return;
            default:
                Assert.True(expected.ToJsonString() == actual?.ToJsonString(), $"{path}: {expected.ToJsonString()} expected, was {actual?.ToJsonString()}");
                return;
        }
    }
}

/// <summary>
/// Number access that works for nodes created from CLR values and for parsed ones.
/// </summary>
public static class JsonNumberExtensions
{
    /// <summary>
    /// The integer value of a JSON number node.
    /// </summary>
    public static long Num(this JsonNode node) => BleSnifferStudio.Model.Json.AsLong(node);
}
