// Topic names and payloads of the MQTT publisher (identical to the Python bridge).
//
//   <base>/availability              online | offline (last will)        QoS 1, retained
//   <base>/status                    engine summary                        QoS 1, retained
//   <base>/frames/ble/<mac>          advertising frames of one advertiser  QoS 0
//   <base>/frames/ble/conn/<aa>      data channel frames of a connection
//   <base>/frames/xn297l/<address>   XN297L frames (_raw for raw / undecodable)
//   <base>/marker, <base>/event      markers and connection events        QoS 1

using System.Text.Json.Nodes;
using BleSnifferStudio.Dissection;
using BleSnifferStudio.Model;

namespace BleSnifferStudio.Mqtt;

/// <summary>
/// Builds topics and payloads.
/// </summary>
public static class MqttTopics
{
    /// <summary>
    /// Hex bytes included in frame payloads.
    /// </summary>
    public const int FrameHexBytes = 64;

    /// <summary>
    /// Topic a frame is published under.
    /// </summary>
    public static string ForFrame(string baseTopic, Frame frame)
    {
        if (frame.Kind == FrameKinds.Mark)
        {
            return $"{baseTopic}/marker";
        }

        if (frame.Kind == FrameKinds.Conn)
        {
            return $"{baseTopic}/event";
        }

        var decoded = frame.Decoded;
        if (frame.Kind == FrameKinds.Ble)
        {
            if (decoded.Str("pdu") == "DATA")
            {
                return $"{baseTopic}/frames/ble/conn/{decoded.Str("aa")!.ToLowerInvariant()}";
            }

            return decoded.Str("adv") is { } adv
                ? $"{baseTopic}/frames/ble/{adv.Replace(":", "").ToLowerInvariant()}"
                : $"{baseTopic}/frames/ble/_other";
        }

        return $"{baseTopic}/frames/xn297l/{decoded.Str("addr")?.ToLowerInvariant() ?? "_raw"}";
    }

    /// <summary>
    /// JSON payload of a BLE / XN297L frame: the "full" shape with hex limited to 64 bytes.
    /// </summary>
    public static string FramePayload(Frame frame) => Json.Dumps(frame.ToJson(Frame.DetailFull, FrameHexBytes));

    /// <summary>
    /// Longest summary in a decoded payload.
    /// </summary>
    public const int SummaryMax = 200;

    /// <summary>
    /// Vendor fields in a decoded payload (at most).
    /// </summary>
    public const int VendorFieldsMax = 12;

    /// <summary>
    /// Topic of the decoded summary: <c>&lt;base&gt;/decoded/ble/conn/&lt;aa&gt;</c> for data channel frames,
    /// <c>&lt;base&gt;/decoded/ble/&lt;mac&gt;</c> for advertising frames that a vendor dissector recognised; null for the rest.
    /// </summary>
    public static string? DecodedTopic(string baseTopic, Frame frame, DissectedFrame tree)
    {
        if (frame.Decoded.Str("pdu") == "DATA")
        {
            return $"{baseTopic}/decoded/ble/conn/{frame.Decoded.Str("aa")!.ToLowerInvariant()}";
        }

        // advertising frames are only worth a decoded message when a protocol above the link layer claimed them
        return frame.Decoded.Str("adv") is { } adv && !tree.Protocol.StartsWith("ll", StringComparison.Ordinal)
            ? $"{baseTopic}/decoded/ble/{adv.Replace(":", "").ToLowerInvariant()}"
            : null;
    }

    /// <summary>
    /// Compact JSON of a decoded frame: <c>{seq,t,dir,proto,summary[,flags][,att{op,handle,uuid,value_hex,n}][,vendor{fields}]}</c>.
    /// Every part is bounded (summary 200 characters, value hex 64 bytes, 12 vendor fields), so the payload has a fixed upper size.
    /// </summary>
    public static string DecodedPayload(Frame frame, DissectedFrame tree)
    {
        var summary = tree.Summary.Length <= SummaryMax ? tree.Summary : tree.Summary[..SummaryMax];
        var json = new JsonObject
        {
            ["seq"] = frame.Seq, ["t"] = frame.TMs, ["dir"] = frame.Decoded.Str("dir"), ["proto"] = tree.Protocol, ["summary"] = summary,
        };
        var nodes = Flatten(tree.Roots).ToList();
        if (nodes.FirstOrDefault(n => n.Abbrev == "att.opcode") is { } op)
        {
            var att = new JsonObject { ["op"] = (long)op.Value.Number };
            if (nodes.FirstOrDefault(n => n.Abbrev == "att.handle") is { } handle)
            {
                att["handle"] = (long)handle.Value.Number;
            }

            if (nodes.FirstOrDefault(n => n.Abbrev == "gatt.uuid") is { } uuid)
            {
                att["uuid"] = uuid.Value.Text ?? uuid.Display;
            }

            if (nodes.FirstOrDefault(n => n.Abbrev is "att.value" or "att.values") is { Value.Type: FieldType.Bytes } value)
            {
                var bytes = value.Value.Bytes.Span;
                att["value_hex"] = Convert.ToHexString(bytes[..Math.Min(FrameHexBytes, bytes.Length)]);
                att["n"] = bytes.Length;
            }

            json["att"] = att;
        }

        if (DissectionJson.Doubts(tree.Flags) is { Length: > 0 } doubts)
        {
            json["flags"] = new JsonArray([.. doubts.Select(d => (JsonNode?)JsonValue.Create(d))]); // uncertain content stays marked
        }

        var vendor = VendorFields(tree, nodes);
        if (vendor is not null)
        {
            json["vendor"] = vendor;
        }

        return Json.Dumps(json);
    }

    // Fields of a protocol above the link layer (for advertising frames): abbreviation suffix and short display text.
    private static JsonObject? VendorFields(DissectedFrame tree, List<FieldNode> nodes)
    {
        if (tree.Protocol.StartsWith("ll", StringComparison.Ordinal) || tree.Protocol is "att" or "smp" or "l2cap" or "l2cap.sig")
        {
            return null;
        }

        var prefix = tree.Protocol + ".";
        var fields = new JsonObject { ["id"] = tree.Protocol };
        var count = 0;
        foreach (var node in nodes.Where(n => n.Abbrev is { } a && a.StartsWith(prefix, StringComparison.Ordinal) && !n.Value.IsNone))
        {
            if (count++ == VendorFieldsMax)
            {
                break;
            }

            var text = node.Display ?? node.Value.ToString();
            fields[node.Abbrev![prefix.Length..]] = text.Length <= 40 ? text : text[..40];
        }

        return fields;
    }

    private static IEnumerable<FieldNode> Flatten(IEnumerable<FieldNode> roots)
    {
        foreach (var node in roots)
        {
            yield return node;
            foreach (var child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    /// <summary>
    /// Retained status payload (a subset of the status tool answer).
    /// </summary>
    public static JsonObject BuildStatus(JsonObject status) => new()
    {
        ["online"] = true, ["version"] = StudioInfo.Version, ["fw"] = status["fw"]?.DeepClone(), ["link"] = status["link"]?.DeepClone(),
        ["mode"] = status["mode"]?.DeepClone(), ["running"] = status["running"]?.DeepClone(), ["port"] = status["port"]?.DeepClone(),
        ["follow"] = status["follow"]?.DeepClone(),
        ["buffer"] = new JsonObject { ["last_seq"] = status["buffer"]!["last_seq"]!.DeepClone() },
        ["counters"] = status["counters"]?.DeepClone(),
    };
}
