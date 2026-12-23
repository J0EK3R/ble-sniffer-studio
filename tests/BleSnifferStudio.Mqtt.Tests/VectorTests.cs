// Topics, payloads and status checked against the Python bridge's golden vectors.

using System.Text.Json.Nodes;
using BleSnifferStudio.Model;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class VectorTests
{
    private const string Base = "ble-sniffer/testpc";

    [Theory]
    [InlineData("stream-ble.json")]
    [InlineData("stream-xn.json")]
    public void TopicsAndPayloadsMatchPython(string file)
    {
        var replay = StreamReplay.Run(file);
        var expected = replay.Vector["frames"]!.AsArray();
        Assert.Equal(expected.Count, replay.Frames.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            var frame = replay.Frames[i];
            Assert.Equal(expected[i]!["mqtt_topic"]!.GetValue<string>(), MqttTopics.ForFrame(Base, frame));
            if (expected[i]!["mqtt_payload"] is { } payload)
            {
                JsonAssert.Equal(payload, JsonNode.Parse(MqttTopics.FramePayload(frame)), $"$[{i}]");
            }
        }
    }

    [Fact]
    public void StatusPayloadMatchesPythonExceptVersion()
    {
        var vector = Vectors.Load("mqtt-status.json");
        var actual = MqttTopics.BuildStatus(vector["input"]!.AsObject());
        var expected = vector["output"]!.AsObject().DeepClone().AsObject();
        Assert.Equal(StudioInfo.Version, actual["version"]!.GetValue<string>());
        expected["version"] = StudioInfo.Version; // the implementation reports its own version
        JsonAssert.Equal(expected, actual);
    }
}
