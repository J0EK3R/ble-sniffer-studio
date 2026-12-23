// Topic names and payloads of the MQTT publisher (identical to the Python bridge).
//
//   <base>/availability              online | offline (last will)        QoS 1, retained
//   <base>/status                    engine summary                        QoS 1, retained
//   <base>/frames/ble/<mac>          advertising frames of one advertiser  QoS 0
//   <base>/frames/ble/conn/<aa>      data channel frames of a connection
//   <base>/frames/xn297l/<address>   XN297L frames (_raw for raw / undecodable)
//   <base>/marker, <base>/event      markers and connection events        QoS 1

using System.Text.Json.Nodes;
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
