// The discovery document: golden documents, unique ids, sanitising, entity sets.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Mqtt.HomeAssistant;
using Xunit;

namespace BleSnifferStudio.Mqtt.Tests;

public class HaDiscoveryTests
{
    private static HaIdentity Identity(string id = "pc1", string prefix = "ble-sniffer", params string[] dongles) =>
        new(new MqttSettings { Id = id, Prefix = prefix }, $"{prefix}/{id}", dongles);

    private static JsonObject Document(HaIdentity identity, bool control) => JsonNode.Parse(HaDiscovery.Build(identity, control, StudioInfo.Version))!.AsObject();

    private static JsonObject Cmps(JsonObject document) => document["cmps"]!.AsObject();

    /// <summary>
    /// Every documented entity of the four entity sets is exactly what the golden file says (version replaced).
    /// </summary>
    [Theory]
    [InlineData("ha-single-off.json", false, false)]
    [InlineData("ha-single-on.json", true, false)]
    [InlineData("ha-multi-off.json", false, true)]
    [InlineData("ha-multi-on.json", true, true)]
    public void DocumentsMatchTheGoldenFiles(string file, bool control, bool multi)
    {
        var golden = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", file)).Replace("{version}", StudioInfo.Version);
        var actual = Document(Identity(dongles: multi ? ["d1", "d-2"] : []), control);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(golden), actual), $"{file} differs from the generated document:\n{actual.ToJsonString()}");
    }

    /// <summary>
    /// One entity set per setting: switches and the recording name with control, the read-only pair without, never both.
    /// </summary>
    [Fact]
    public void ControlSwapsTheEntitySet()
    {
        var off = Cmps(Document(Identity(), false)).Select(c => c.Key).ToList();
        var on = Cmps(Document(Identity(), true)).Select(c => c.Key).ToList();
        Assert.Contains("capturing", off);
        Assert.Contains("recording_active", off);
        Assert.DoesNotContain("capture", off);
        Assert.DoesNotContain("recording_name", off);
        Assert.Equal(["capture", "recording", "recording_name"], on.Where(k => k is "capture" or "recording" or "recording_name"));
        Assert.DoesNotContain("capturing", on);
        Assert.DoesNotContain("recording_active", on);
    }

    /// <summary>
    /// Without control no component has a command topic.
    /// </summary>
    [Fact]
    public void NoCommandTopicWithoutControl()
    {
        Assert.DoesNotContain("command_topic", HaDiscovery.Build(Identity(dongles: ["d1", "d2"]), false, "1"));
    }

    /// <summary>
    /// Unique ids are unique inside a document, start with the node id and differ for two PCs; the same settings give the same ids.
    /// </summary>
    [Fact]
    public void UniqueIdsAreStableAndDifferPerPc()
    {
        string[] Ids(HaIdentity i) => [.. Cmps(Document(i, true)).Select(c => c.Value!["unique_id"]!.GetValue<string>())];
        var one = Ids(Identity("pc1", dongles: ["d1", "d2"]));
        Assert.Equal(one.Length, one.Distinct().Count());
        Assert.All(one, id => Assert.StartsWith("ble_sniffer_pc1_", id));
        Assert.Equal(one, Ids(Identity("pc1", dongles: ["d1", "d2"])));
        Assert.Empty(one.Intersect(Ids(Identity("pc2", dongles: ["d1", "d2"]))));
    }

    /// <summary>
    /// Characters outside a-z 0-9 _ in the prefix or id never reach the node id; document and ids stay free of them.
    /// </summary>
    [Theory]
    [InlineData("My PC/1", "a b/c", "a_b_c_my_pc_1")]
    [InlineData("pc-1", "ble-sniffer", "ble_sniffer_pc_1")]
    [InlineData("PC1", "BLE", "ble_pc1")]
    public void NodeIdIsSanitised(string id, string prefix, string expected)
    {
        var identity = Identity(id, prefix);
        Assert.Equal(expected, identity.NodeId);
        Assert.Equal($"homeassistant/device/{expected}/config", identity.ConfigTopic);
        Assert.All(Cmps(Document(identity, true)), c => Assert.Matches("^[a-z0-9_]+$", c.Value!["unique_id"]!.GetValue<string>()));
    }

    /// <summary>
    /// Dongle ids that only differ in - and _ still give different object ids.
    /// </summary>
    [Fact]
    public void CollidingDongleIdsStayDistinct()
    {
        var keys = Cmps(Document(Identity(dongles: ["a-b", "a_b"]), false)).Select(c => c.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Contains("connected_a_b", keys);
        Assert.Contains("connected_a_b_2", keys);
    }

    /// <summary>
    /// A custom device name is used; no host name, address or path is in the document.
    /// </summary>
    [Fact]
    public void DeviceNameAndNoPrivateData()
    {
        var identity = new HaIdentity(new MqttSettings { Id = "pc1", Prefix = "bs", HaDeviceName = "Lab" }, "bs/pc1", []);
        var document = Document(identity, true);
        Assert.Equal("Lab", document["dev"]!["name"]!.GetValue<string>());
        var text = document.ToJsonString();
        Assert.DoesNotContain(Environment.MachineName.ToLowerInvariant() + ".", text.ToLowerInvariant());
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.DirectorySeparatorChar + "home", text);
    }

    /// <summary>
    /// The pattern of the recording name entity accepts what the recorder accepts and rejects the rest.
    /// </summary>
    [Theory]
    [InlineData("take-1", true)]
    [InlineData("", true)]
    [InlineData("a.b_c", true)]
    [InlineData(".hidden", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    public void RecordingNamePatternMatchesTheRecorderRule(string name, bool ok)
    {
        var pattern = Cmps(Document(Identity(), true))["recording_name"]!["pattern"]!.GetValue<string>();
        Assert.Equal(ok, System.Text.RegularExpressions.Regex.IsMatch(name, pattern));
        Assert.Equal(ok && name.Length > 0, HaStatus.IsValidName(name));
    }
}
