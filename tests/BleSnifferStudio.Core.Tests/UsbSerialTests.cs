// Tests of the USB serial number extraction and of the port table with serial numbers.

using BleSnifferStudio.Link;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class UsbSerialTests
{
    /// <summary>
    /// A plain USB device has its serial number in the last part of the instance id.
    /// </summary>
    [Fact]
    public void PlainDeviceSerial() =>
        Assert.Equal("E7A2C3F10B5D9A44", UsbSerial.FromInstanceId(@"USB\VID_2FE3&PID_0100\E7A2C3F10B5D9A44"));

    /// <summary>
    /// A generated id (contains an ampersand) is not a serial number; neither is a non-USB id.
    /// </summary>
    [Theory]
    [InlineData(@"USB\VID_2FE3&PID_0100&MI_00\6&1A2B3C4D&0&0000")]
    [InlineData(@"ACPI\PNP0501\1")]
    [InlineData("")]
    public void GeneratedOrForeignIdsHaveNoSerial(string id) => Assert.Equal("", UsbSerial.FromInstanceId(id));

    /// <summary>
    /// A function of a composite device is recognised by the interface marker (the serial is then read from the parent).
    /// </summary>
    [Fact]
    public void CompositeFunctionIsRecognised()
    {
        Assert.True(UsbSerial.IsCompositeFunction(@"USB\VID_2FE3&PID_0100&MI_00\6&1A2B3C4D&0&0000"));
        Assert.False(UsbSerial.IsCompositeFunction(@"USB\VID_2FE3&PID_0100\E7A2C3F10B5D9A44"));
    }

    /// <summary>
    /// The port table shows the serial number when there is one and is unchanged otherwise.
    /// </summary>
    [Fact]
    public void DescribeShowsSerialOnlyWhenKnown()
    {
        var without = PortSelection.Describe([new PortInfo("COM3", 0x2FE3, 0x0100, "XN297L Sniffer", "Vendor")]);
        var with = PortSelection.Describe([new PortInfo("COM3", 0x2FE3, 0x0100, "XN297L Sniffer", "Vendor", "ABC123")]);
        Assert.DoesNotContain("serial", without);
        Assert.EndsWith("  serial ABC123", with);
    }
}
