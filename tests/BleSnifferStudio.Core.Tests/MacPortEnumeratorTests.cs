// Tests of the macOS serial port discovery: the ioreg plist parser (hand written fixtures, NOT captured from a Mac) and the name filter.

using BleSnifferStudio.Link;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// The fixtures follow the documented layout of <c>ioreg -r -c IOUSBHostDevice -l -a</c>; the macOS checklist asks a tester for a real capture.
/// </summary>
public sealed class MacPortEnumeratorTests
{
    // One USB device with a serial port below an interface: device -> interface -> ... -> IOSerialBSDClient.
    private static string Device(string name, int vid, int pid, string product, string? serial, string callout) => $"""
        <dict>
          <key>IORegistryEntryName</key><string>{name}</string>
          <key>idVendor</key><integer>{vid}</integer>
          <key>idProduct</key><integer>{pid}</integer>
          <key>USB Product Name</key><string>{product}</string>
          <key>USB Vendor Name</key><string>Zephyr Project</string>
          {(serial is null ? "" : $"<key>USB Serial Number</key><string>{serial}</string>")}
          <key>IORegistryEntryChildren</key>
          <array>
            <dict>
              <key>IORegistryEntryName</key><string>IOUSBHostInterface</string>
              <key>bInterfaceNumber</key><integer>0</integer>
              <key>IORegistryEntryChildren</key>
              <array>
                <dict>
                  <key>IORegistryEntryName</key><string>IOSerialBSDClient</string>
                  <key>IOCalloutDevice</key><string>{callout}</string>
                  <key>IODialinDevice</key><string>{callout.Replace("/dev/cu.", "/dev/tty.")}</string>
                </dict>
              </array>
            </dict>
          </array>
        </dict>
        """;

    private static string Plist(params string[] devices) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><array>{string.Concat(devices)}</array></plist>
        """;

    /// <summary>
    /// A single dongle gives its ids, strings and serial number for the callout device.
    /// </summary>
    [Fact]
    public void SingleDongleIsParsed()
    {
        var port = Assert.Single(MacPortEnumerator.Parse(Plist(Device("XN297L Sniffer", 0x2FE3, 0x0100, "XN297L Sniffer", "SN1", "/dev/cu.usbmodem1101"))));
        Assert.Equal(new PortInfo("/dev/cu.usbmodem1101", 0x2FE3, 0x0100, "XN297L Sniffer", "Zephyr Project", "SN1"), port);
    }

    /// <summary>
    /// Two dongles with different serial numbers give two entries.
    /// </summary>
    [Fact]
    public void TwoDonglesKeepTheirSerials()
    {
        var ports = MacPortEnumerator.Parse(Plist(
            Device("A", 0x2FE3, 0x0100, "XN297L Sniffer", "AAA", "/dev/cu.usbmodemA"),
            Device("B", 0x2FE3, 0x0100, "XN297L Sniffer", "BBB", "/dev/cu.usbmodemB")));
        Assert.Equal(["AAA", "BBB"], ports.Select(p => p.Serial).ToArray());
    }

    /// <summary>
    /// A USB device without a serial port (a keyboard) gives nothing; a device without serial number gives an empty one.
    /// </summary>
    [Fact]
    public void DeviceWithoutCalloutIsSkippedAndMissingSerialIsEmpty()
    {
        const string keyboard = "<dict><key>idVendor</key><integer>1452</integer><key>idProduct</key><integer>1</integer></dict>";
        var ports = MacPortEnumerator.Parse(Plist(keyboard, Device("A", 0x2FE3, 0x0100, "XN297L Sniffer", null, "/dev/cu.usbmodemA")));
        Assert.Equal("", Assert.Single(ports).Serial);
    }

    /// <summary>
    /// A serial device behind a hub belongs to the hub child, not to the hub (hub and child are both top-level matches of ioreg -r).
    /// </summary>
    [Fact]
    public void NestedDeviceKeepsItsOwnIds()
    {
        var child = Device("Dongle", 0x2FE3, 0x0100, "XN297L Sniffer", "S", "/dev/cu.usbmodemH");
        var hub = $"""
            <dict><key>idVendor</key><integer>1507</integer><key>idProduct</key><integer>1552</integer>
              <key>IORegistryEntryChildren</key><array>{child}</array></dict>
            """;
        var ports = MacPortEnumerator.Parse(Plist(hub));
        Assert.Equal(0x2FE3, Assert.Single(ports).Vid);
    }

    /// <summary>
    /// Malformed, empty or missing output gives no ids and no exception.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<plist><array><dict>")]
    [InlineData("not xml")]
    [InlineData("<plist><dict/></plist>")]
    public void BadInputGivesNothing(string? text) => Assert.Empty(MacPortEnumerator.Parse(text));

    /// <summary>
    /// Only /dev/cu.* is listed, the tty.* twins are dropped; ids are attached by callout name.
    /// </summary>
    [Fact]
    public void ListKeepsCalloutPortsOnly()
    {
        var plist = Plist(Device("A", 0x2FE3, 0x0100, "XN297L Sniffer", "S", "/dev/cu.usbmodem1101"));
        var names = new[] { "/dev/tty.usbmodem1101", "/dev/cu.usbmodem1101", "/dev/cu.Bluetooth-Incoming-Port", "/dev/tty.Bluetooth-Incoming-Port" };
        var list = new MacPortEnumerator(() => names, () => plist).List();
        Assert.Equal(["/dev/cu.Bluetooth-Incoming-Port", "/dev/cu.usbmodem1101"], list.Select(p => p.Device).ToArray());
        Assert.Equal("2FE3:0100", list[1].UsbId);
        Assert.Equal("", list[0].UsbId);
    }

    /// <summary>
    /// A failing ioreg leaves the names without ids.
    /// </summary>
    [Fact]
    public void MissingIoregKeepsNames()
    {
        var list = new MacPortEnumerator(() => ["/dev/cu.usbmodem1101"], () => null).List();
        Assert.Equal(new PortInfo("/dev/cu.usbmodem1101"), Assert.Single(list));
    }
}
