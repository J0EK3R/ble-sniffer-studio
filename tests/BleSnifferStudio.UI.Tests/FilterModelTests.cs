// The filter form model: translation into the MCP filter object and validation.

using BleSnifferStudio.UI.Components;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public class FilterModelTests
{
    [Fact]
    public void EmptyFormBuildsAnEmptyFilter() => Assert.Empty(new FilterModel().Build());

    [Fact]
    public void FieldsBecomeFilterKeys()
    {
        var filter = new FilterModel { Kind = "ble", Mac = " AA:BB:CC:DD:EE:FF ", Channel = "37", RssiMin = "-70", CrcOk = "true", Hex = "D6??" }.Build();
        Assert.Equal("ble", filter["kind"]!.GetValue<string>());
        Assert.Equal("AA:BB:CC:DD:EE:FF", filter["mac"]!.GetValue<string>());
        Assert.Equal(37, filter["channel"]!.GetValue<int>());
        Assert.Equal(-70, filter["rssi_min"]!.GetValue<int>());
        Assert.True(filter["crc_ok"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("channel", "abc", "'channel' must be an integer")]
    [InlineData("hex", "ZZ", "filter 'hex': 'ZZ' is not a hex byte or ??")]
    [InlineData("json", "[1]", "filter must be a JSON object")]
    [InlineData("json", "{\"nope\":1}", "unknown filter key")]
    public void InvalidInputReportsTheMcpText(string field, string value, string expected)
    {
        var model = new FilterModel();
        switch (field)
        {
            case "channel": model.Channel = value; break;
            case "hex": model.Hex = value; break;
            default: (model.JsonMode, model.JsonText) = (true, value); break;
        }

        Assert.Contains(expected, model.Validate(out _));
    }

    [Fact]
    public void JsonModeUsesThePastedFilter()
    {
        var model = new FilterModel { JsonMode = true, JsonText = "{\"name\":\"Lamp\"}" };
        Assert.Null(model.Validate(out var filter));
        Assert.Equal("Lamp", filter["name"]!.GetValue<string>());
    }
}
