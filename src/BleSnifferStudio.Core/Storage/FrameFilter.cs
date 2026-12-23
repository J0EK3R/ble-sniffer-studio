// Frame filters used by get_frames, wait_for, save_pcap and the MQTT publish filter (port of filters.py).
//
// A filter is a JSON object. All given keys are ANDed; a list value means OR over its entries. An empty filter
// matches every frame. Unknown keys and malformed values raise FilterException naming the valid keys. Filters are
// compiled once and are pure: Match has no side effects.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Storage;

/// <summary>
/// The filter object is malformed; the message is shown to the caller verbatim.
/// </summary>
public sealed class FilterException(string message) : Exception(message);

/// <summary>
/// A compiled, immutable frame filter.
/// </summary>
public sealed class FrameFilter
{
    /// <summary>
    /// Maximum length of a <c>hex</c> pattern in bytes.
    /// </summary>
    public const int HexPatternMaxBytes = 128;

    /// <summary>
    /// All valid filter keys in documentation order.
    /// </summary>
    public static readonly string[] ValidKeys =
    [
        "kind", "mac", "aa", "address", "name", "channel", "rssi_min", "rssi_max", "crc_ok", "pdu", "dir", "hex",
        "offset", "where", "label",
    ];

    /// <summary>
    /// Key that narrows the frames to one or several dongles (string or list of strings). Accepted everywhere, but not part of
    /// <see cref="ValidKeys"/>: that list is quoted in an error text the single dongle surface keeps byte for byte.
    /// </summary>
    public const string DongleKey = "dongle";

    private readonly List<Func<Frame, bool>> _checks = [];
    private string? _defaultDongle;

    private FrameFilter()
    {
    }

    /// <summary>
    /// A filter that matches every frame.
    /// </summary>
    public static FrameFilter MatchAll { get; } = new();

    /// <summary>
    /// Compiles <paramref name="spec"/> (an object, or null for "match everything").
    /// </summary>
    /// <exception cref="FilterException">The filter is malformed.</exception>
    /// <param name="spec">The filter object.</param>
    /// <param name="defaultDongle">Dongle id of frames that carry none (the single dongle setup: <c>d1</c>).</param>
    public static FrameFilter Compile(JsonNode? spec, string? defaultDongle = null)
    {
        if (spec is null)
        {
            return new FrameFilter();
        }

        if (spec is not JsonObject obj)
        {
            throw new FilterException("filter must be a JSON object");
        }

        var unknown = obj.Select(p => p.Key).Where(k => !ValidKeys.Contains(k) && k != DongleKey).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new FilterException(
                $"unknown filter key(s) [{string.Join(", ", unknown.Select(k => "'" + k + "'"))}]; valid keys: {string.Join(", ", ValidKeys)}");
        }

        var filter = new FrameFilter { _defaultDongle = defaultDongle };
        filter.CompileKeys(obj);
        return filter;
    }

    /// <summary>
    /// True if <paramref name="frame"/> satisfies every key of the filter.
    /// </summary>
    public bool Match(Frame frame) => _checks.All(check => check(frame));

    // Python str() of a JSON value: strings as they are, other scalars in their Python spelling.
    internal static string PyStr(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "True" : "False",
        _ => node.ToJsonString(),
    };

    // True for a JSON integer (not a bool, not a float such as 37.0).
    internal static bool IsInteger(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number
        && node.ToJsonString().All(c => c is >= '0' and <= '9' or '-');

    private static List<JsonNode?> AsList(JsonNode? node) =>
        node is JsonArray array ? array.ToList() : [node];

    private static string HexDigits(JsonNode? value, int length, string key)
    {
        var text = PyStr(value);
        var digits = text.Replace(":", "").Replace(" ", "").ToUpperInvariant();
        if (digits.Length != length || !digits.All(Uri.IsHexDigit))
        {
            throw new FilterException($"filter '{key}': '{text}' is not {length / 2} hex bytes");
        }

        return digits;
    }

    private static long IntValue(JsonNode? value, string key)
    {
        if (!IsInteger(value))
        {
            throw new FilterException($"filter '{key}' must be an integer");
        }

        return Json.AsLong(value!);
    }

    private void CompileKeys(JsonObject spec)
    {
        if (spec.TryGetPropertyValue("kind", out var kindNode))
        {
            var kinds = AsList(kindNode).Select(k => PyStr(k).ToLowerInvariant()).ToList();
            if (kinds.Any(k => !FrameKinds.All.Contains(k)))
            {
                throw new FilterException($"filter 'kind' must be one of {string.Join(", ", FrameKinds.All)}");
            }

            _checks.Add(f => kinds.Contains(f.Kind));
        }

        if (spec.TryGetPropertyValue(DongleKey, out var dongleNode))
        {
            var ids = AsList(dongleNode).Select(PyStr).ToHashSet(StringComparer.Ordinal);
            _checks.Add(f => f.Kind == FrameKinds.Mark || ((f.Dongle ?? _defaultDongle) is { } id && ids.Contains(id))); // a marker belongs to no dongle: it stays visible
        }

        if (spec.TryGetPropertyValue("mac", out var macNode))
        {
            var macs = AsList(macNode).Select(m => HexDigits(m, 12, "mac")).ToHashSet();
            _checks.Add(f => new[] { "adv", "target" }.Any(k => macs.Contains((f.Decoded.Str(k) ?? "").Replace(":", ""))));
        }

        if (spec.TryGetPropertyValue("aa", out var aaNode))
        {
            var aas = AsList(aaNode).Select(a => HexDigits(a, 8, "aa")).ToHashSet();
            _checks.Add(f => f.Decoded.Str("aa") is { } aa && aas.Contains(aa));
        }

        if (spec.TryGetPropertyValue("address", out var addressNode))
        {
            var addrs = AsList(addressNode)
                .Select(a => HexDigits(a, PyStr(a).Replace(":", "").Replace(" ", "").Length, "address")).ToHashSet();
            if (addrs.Any(a => a.Length is not (6 or 8 or 10)))
            {
                throw new FilterException("filter 'address' must be 3 to 5 hex bytes");
            }

            _checks.Add(f => f.Decoded.Str("addr") is { } addr && addrs.Contains(addr));
        }

        if (spec.TryGetPropertyValue("name", out var nameNode))
        {
            var needle = PyStr(nameNode).ToLowerInvariant();
            _checks.Add(f => (f.Decoded.Str("name") ?? "").ToLowerInvariant().Contains(needle, StringComparison.Ordinal));
        }

        if (spec.TryGetPropertyValue("channel", out var channelNode))
        {
            var channels = AsList(channelNode).Select(c => IntValue(c, "channel")).ToList();
            _checks.Add(f => f.Channel is { } ch && channels.Contains(ch));
        }

        if (spec.TryGetPropertyValue("rssi_min", out var minNode))
        {
            var low = IntValue(minNode, "rssi_min");
            _checks.Add(f => f.Rssi is { } r && r >= low);
        }

        if (spec.TryGetPropertyValue("rssi_max", out var maxNode))
        {
            var high = IntValue(maxNode, "rssi_max");
            _checks.Add(f => f.Rssi is { } r && r <= high);
        }

        if (spec.TryGetPropertyValue("crc_ok", out var crcNode))
        {
            if (crcNode is not JsonValue cv || !cv.TryGetValue<bool>(out var want))
            {
                throw new FilterException("filter 'crc_ok' must be true or false");
            }

            _checks.Add(f => f.CrcOk is { } crc && crc == want);
        }

        if (spec.TryGetPropertyValue("pdu", out var pduNode))
        {
            var names = AsList(pduNode).Select(p => PyStr(p).ToUpperInvariant()).ToHashSet();
            _checks.Add(f => names.Contains((f.Decoded.Str("pdu") ?? "").ToUpperInvariant()));
        }

        if (spec.TryGetPropertyValue("dir", out var dirNode))
        {
            if (dirNode is not JsonValue dv || !dv.TryGetValue<string>(out var dir) || dir is not ("M->S" or "S->M"))
            {
                throw new FilterException("filter 'dir' must be 'M->S' or 'S->M'");
            }

            _checks.Add(f => f.Decoded.Str("dir") == dir);
        }

        CompileHex(spec);
        CompileTail(spec);
    }

    // The "where" and "label" keys.
    private void CompileTail(JsonObject spec)
    {
        if (spec.TryGetPropertyValue("where", out var whereNode))
        {
            if (whereNode is not JsonObject where)
            {
                throw new FilterException("filter 'where' must be an object of field values");
            }

            var wanted = where.Select(p => (p.Key, Value: p.Value)).ToList();
            _checks.Add(f => wanted.All(w => f.MatchFields.TryGetValue(w.Key, out var actual) && JsonEquals(actual, w.Value)));
        }

        if (spec.TryGetPropertyValue("label", out var labelNode))
        {
            var needle = PyStr(labelNode);
            _checks.Add(f => f.Label is { } label && label.Contains(needle, StringComparison.Ordinal));
        }
    }

    // Strict JSON equality between a decoded field value and a filter value (deviation D5: no True == 1).
    private static bool JsonEquals(object actual, JsonNode? wanted)
    {
        if (wanted is not JsonValue value)
        {
            return false;
        }

        return actual switch
        {
            string s => value.TryGetValue<string>(out var w) && w == s,
            bool b => value.TryGetValue<bool>(out var w) && w == b,
            int or long or double => value.GetValueKind() == JsonValueKind.Number
                && Json.AsDouble(value) == Convert.ToDouble(actual, CultureInfo.InvariantCulture),
            _ => false,
        };
    }

    // The "hex" / "offset" pair: byte pattern searched (or anchored) in the searchable frame body.
    private void CompileHex(JsonObject spec)
    {
        var hasOffset = spec.TryGetPropertyValue("offset", out var offsetNode);
        if (hasOffset && !spec.ContainsKey("hex"))
        {
            throw new FilterException("filter 'offset' needs 'hex'");
        }

        if (!spec.TryGetPropertyValue("hex", out var hexNode))
        {
            return;
        }

        var pattern = CompilePattern(hexNode);
        if (hasOffset)
        {
            var offset = IntValue(offsetNode, "offset");
            if (offset < 0)
            {
                throw new FilterException("filter 'offset' must be >= 0");
            }

            _checks.Add(f => MatchesAt(f.Pdu, pattern, offset));
        }
        else
        {
            _checks.Add(f =>
            {
                for (var i = 0; i + pattern.Length <= f.Pdu.Length; i++)
                {
                    if (MatchesAt(f.Pdu, pattern, i))
                    {
                        return true;
                    }
                }

                return false;
            });
        }
    }

    // Compiles a pattern like "7DB7A7??80": null entries are wildcard bytes.
    private static byte?[] CompilePattern(JsonNode? text)
    {
        var clean = PyStr(text).Replace(" ", "").ToUpperInvariant();
        if (clean.Length == 0 || clean.Length % 2 != 0)
        {
            throw new FilterException("filter 'hex' needs an even number of hex digits (use ?? for any byte)");
        }

        if (clean.Length / 2 > HexPatternMaxBytes)
        {
            throw new FilterException($"filter 'hex' is longer than {HexPatternMaxBytes} bytes");
        }

        var result = new byte?[clean.Length / 2];
        for (var i = 0; i < result.Length; i++)
        {
            var pair = clean.Substring(i * 2, 2);
            if (pair == "??")
            {
                result[i] = null;
            }
            else if (pair.All(Uri.IsHexDigit))
            {
                result[i] = Convert.ToByte(pair, 16);
            }
            else
            {
                throw new FilterException($"filter 'hex': '{pair}' is not a hex byte or ??");
            }
        }

        return result;
    }

    private static bool MatchesAt(byte[] data, byte?[] pattern, long offset)
    {
        if (offset + pattern.Length > data.Length)
        {
            return false;
        }

        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] is { } b && data[offset + i] != b)
            {
                return false;
            }
        }

        return true;
    }
}
