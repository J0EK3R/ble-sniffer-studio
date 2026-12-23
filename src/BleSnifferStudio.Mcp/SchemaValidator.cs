// Argument validation against the JSON-Schema subset used by the tools (type, enum, minimum, maximum, minLength,
// maxLength, required, additionalProperties). Port of validate() of tools.py: clients get a precise error text.

using System.Text.Json;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Mcp;

/// <summary>
/// Validates tool arguments.
/// </summary>
public static class SchemaValidator
{
    // JSON type check (a bool is not an integer, an integer is a number).
    private static bool TypeOk(JsonNode? value, string expected) => expected switch
    {
        "string" => value is JsonValue s && s.TryGetValue<string>(out _),
        "boolean" => value is JsonValue b && b.TryGetValue<bool>(out _),
        "object" => value is JsonObject,
        "array" => value is JsonArray,
        "integer" => value is JsonValue n && n.GetValueKind() == JsonValueKind.Number && IsIntegerText(n.ToJsonString()),
        "number" => value is JsonValue m && m.GetValueKind() == JsonValueKind.Number,
        _ => false,
    };

    private static bool IsIntegerText(string text) => text.All(c => c is >= '0' and <= '9' or '-');

    // Python repr of a JSON scalar inside an enum list: 'text' for strings, plain numbers.
    private static string Repr(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? $"'{s}'" : node?.ToJsonString() ?? "None";

    /// <summary>
    /// Checks <paramref name="args"/> against <paramref name="schema"/>; throws <see cref="ToolException"/> naming the first problem.
    /// </summary>
    public static void Validate(JsonObject schema, JsonNode? args)
    {
        if (args is not JsonObject arguments)
        {
            throw new ToolException("arguments must be an object");
        }

        var props = schema["properties"] as JsonObject ?? [];
        foreach (var required in schema["required"]?.AsArray() ?? [])
        {
            if (!arguments.ContainsKey(required!.GetValue<string>()))
            {
                throw new ToolException($"missing argument '{required.GetValue<string>()}'");
            }
        }

        foreach (var (key, value) in arguments)
        {
            if (props[key] is not JsonObject spec)
            {
                throw new ToolException($"unknown argument '{key}'", "valid arguments: " + string.Join(", ", props.Select(p => p.Key)));
            }

            var type = spec["type"]!.GetValue<string>();
            if (!TypeOk(value, type))
            {
                throw new ToolException($"argument '{key}' must be of type {type}");
            }

            if (spec["enum"] is JsonArray allowed && !allowed.Any(a => a!.ToJsonString() == value!.ToJsonString()))
            {
                throw new ToolException($"argument '{key}' must be one of [{string.Join(", ", allowed.Select(Repr))}]");
            }

            CheckRange(key, value!, type, spec);
        }
    }

    private static void CheckRange(string key, JsonNode value, string type, JsonObject spec)
    {
        if (type is "integer" or "number")
        {
            var number = Json.AsDouble(value);
            var low = spec["minimum"] is { } min ? Json.AsDouble(min) : double.NegativeInfinity;
            var high = spec["maximum"] is { } max ? Json.AsDouble(max) : double.PositiveInfinity;
            if (number < low || number > high)
            {
                throw new ToolException($"argument '{key}' must be {Bound(spec["minimum"], "-inf")}..{Bound(spec["maximum"], "inf")}");
            }
        }

        if (type == "string")
        {
            var length = value.GetValue<string>().Length;
            var low = spec["minLength"] is { } min ? (int)Json.AsLong(min) : 0;
            var high = spec["maxLength"] is { } max ? (int)Json.AsLong(max) : 1_000_000_000;
            if (length < low || length > high)
            {
                throw new ToolException($"argument '{key}' must be {low}..{high} characters long");
            }
        }
    }

    // A bound as it is printed in the error text: the schema value, or inf / -inf when the schema has none.
    private static string Bound(JsonNode? node, string fallback) => node?.ToJsonString() ?? fallback;
}
