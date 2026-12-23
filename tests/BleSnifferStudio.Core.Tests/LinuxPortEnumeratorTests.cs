// Tests of the Linux serial port discovery against a fake sysfs tree made of real symlinks (the layout of the kernel).

using BleSnifferStudio.Link;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Builds a sysfs lookalike in a temp directory and checks what <see cref="LinuxPortEnumerator"/> reads from it.
/// </summary>
public sealed class LinuxPortEnumeratorTests : IDisposable
{
    private readonly string _sys = Path.Combine(Path.GetTempPath(), "bss-sysfs-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Creates the empty tree.
    /// </summary>
    public LinuxPortEnumeratorTests() => Directory.CreateDirectory(Path.Combine(_sys, "class", "tty"));

    /// <summary>
    /// Removes the tree.
    /// </summary>
    public void Dispose() => Directory.Delete(_sys, true);

    // Writes a text file (and its directory).
    private static void Write(string dir, string file, string text)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), text + "\n");
    }

    // The USB device directory with its attributes; returns its path.
    private string UsbDevice(string name, string vid, string pid, string? product, string? manufacturer, string? serial)
    {
        var dir = Path.Combine(_sys, "devices", "pci0000:00", "0000:00:14.0", "usb1", name);
        Write(dir, "idVendor", vid);
        Write(dir, "idProduct", pid);
        if (product is not null) { Write(dir, "product", product); }
        if (manufacturer is not null) { Write(dir, "manufacturer", manufacturer); }
        if (serial is not null) { Write(dir, "serial", serial); }
        return dir;
    }

    // class/tty/<tty> -> the real tty directory (below `parent`), whose `device` link points at `deviceTarget` (a path relative to the tty directory).
    private void Tty(string tty, string parent, string deviceTarget)
    {
        var real = Path.Combine(parent, "tty", tty);
        Directory.CreateDirectory(real);
        Directory.CreateSymbolicLink(Path.Combine(real, "device"), deviceTarget);
        Directory.CreateSymbolicLink(Path.Combine(_sys, "class", "tty", tty), Path.GetRelativePath(Path.Combine(_sys, "class", "tty"), real));
    }

    // A CDC ACM dongle: device = the USB interface (usb device / "1-2:1.0"), the tty sits below the interface.
    private void Acm(string tty, string usbName, string serial)
    {
        var usb = UsbDevice(usbName, "2fe3", "0100", "XN297L Sniffer", "Zephyr Project", serial);
        var iface = Path.Combine(usb, usbName + ":1.0");
        Directory.CreateDirectory(iface);
        Tty(tty, iface, "../..");
    }

    private LinuxPortEnumerator Enumerator(params string[] names) => new(_sys, () => names);

    // The enumerator reads Unix paths; Windows runs of the suite skip these tests.
    private static bool CanLink()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var dir = Path.Combine(Path.GetTempPath(), "bss-linkprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(dir, "l"), "x");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// ttyACM: the device link points at the USB interface, the ids are one level above it.
    /// </summary>
    [Fact]
    public void AcmPortReadsIdsFromTheUsbDeviceAboveTheInterface()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        Acm("ttyACM0", "1-2", "SN123");
        var port = Assert.Single(Enumerator("/dev/ttyACM0").List());
        Assert.Equal("/dev/ttyACM0", port.Device);
        Assert.Equal(0x2FE3, port.Vid);
        Assert.Equal(0x0100, port.Pid);
        Assert.Equal("XN297L Sniffer", port.Product);
        Assert.Equal("Zephyr Project", port.Manufacturer);
        Assert.Equal("SN123", port.Serial);
        Assert.Equal("2FE3:0100", port.UsbId);
    }

    /// <summary>
    /// ttyUSB (usb-serial): the device link points one level deeper (the usb-serial port below the interface).
    /// </summary>
    [Fact]
    public void UsbSerialPortReadsIdsOneLevelDeeper()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        var usb = UsbDevice("1-3", "10c4", "ea60", "CP2102 USB to UART", "Silicon Labs", "0001");
        var iface = Path.Combine(usb, "1-3:1.0");
        var port = Path.Combine(iface, "ttyUSB0");
        Directory.CreateDirectory(port);
        Tty("ttyUSB0", port, "../.."); // the usb-serial port directory: one level below the interface
        var info = Assert.Single(Enumerator("/dev/ttyUSB0").List());
        Assert.Equal(0x10C4, info.Vid);
        Assert.Equal("CP2102 USB to UART", info.Product);
        Assert.Equal("0001", info.Serial);
    }

    /// <summary>
    /// A real UART (device link, but no USB device above it) is listed with its name only.
    /// </summary>
    [Fact]
    public void NonUsbPortWithDeviceLinkHasNoIds()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        var platform = Path.Combine(_sys, "devices", "platform", "soc", "fe201000.serial");
        Directory.CreateDirectory(platform);
        Tty("ttyAMA0", platform, "..");
        var info = Assert.Single(Enumerator("/dev/ttyAMA0").List());
        Assert.Equal(new PortInfo("/dev/ttyAMA0"), info);
    }

    /// <summary>
    /// The 32 phantom ttyS entries (no device link) are hidden; ttyS with a device link stays; other names without link stay.
    /// </summary>
    [Fact]
    public void PhantomSerialPortsAreHidden()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        Directory.CreateDirectory(Path.Combine(_sys, "class", "tty", "ttyS1"));
        var uart = Path.Combine(_sys, "devices", "platform", "serial8250");
        Directory.CreateDirectory(uart);
        Tty("ttyS0", uart, "..");
        Directory.CreateDirectory(Path.Combine(_sys, "class", "tty", "ttyGS0"));
        var names = Enumerator("/dev/ttyS0", "/dev/ttyS1", "/dev/ttyGS0").List().Select(p => p.Device).ToArray();
        Assert.Equal(["/dev/ttyGS0", "/dev/ttyS0"], names); // ordinal order
    }

    /// <summary>
    /// Missing attribute files give empty strings, a missing serial is not an error.
    /// </summary>
    [Fact]
    public void MissingAttributesAreEmpty()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        var usb = UsbDevice("1-4", "2fe3", "0100", null, null, null);
        var iface = Path.Combine(usb, "1-4:1.0");
        Directory.CreateDirectory(iface);
        Tty("ttyACM1", iface, "../..");
        var info = Assert.Single(Enumerator("/dev/ttyACM1").List());
        Assert.Equal(("", "", ""), (info.Product, info.Manufacturer, info.Serial));
        Assert.Equal("2FE3:0100", info.UsbId);
    }

    /// <summary>
    /// A port the kernel does not know (no class entry at all) is listed with its name only.
    /// </summary>
    [Fact]
    public void UnknownPortIsListedByName()
    {
        var info = Assert.Single(Enumerator("/dev/ttyUSB9").List());
        Assert.Equal(new PortInfo("/dev/ttyUSB9"), info);
    }

    /// <summary>
    /// An unreadable attribute does not fail the listing.
    /// </summary>
    [Fact]
    public void BrokenIdFileIsIgnored()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        Acm("ttyACM2", "1-5", "S");
        File.WriteAllText(Path.Combine(_sys, "devices", "pci0000:00", "0000:00:14.0", "usb1", "1-5", "idVendor"), "zzzz");
        var info = Assert.Single(Enumerator("/dev/ttyACM2").List());
        Assert.Null(info.Vid);
        Assert.Equal("", info.UsbId);
    }

    /// <summary>
    /// Two dongles are told apart by their serial numbers.
    /// </summary>
    [Fact]
    public void TwoDonglesKeepTheirOwnSerials()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        Acm("ttyACM0", "1-2", "AAA");
        Acm("ttyACM1", "1-6", "BBB");
        var list = Enumerator("/dev/ttyACM1", "/dev/ttyACM0").List();
        Assert.Equal(["/dev/ttyACM0", "/dev/ttyACM1"], list.Select(p => p.Device).ToArray());
        Assert.Equal(["AAA", "BBB"], list.Select(p => p.Serial).ToArray());
    }

    /// <summary>
    /// The automatic selection finds the dongle between phantom ports (rule 4 used to fail with 32 ttyS entries).
    /// </summary>
    [Fact]
    public void SelectionFindsTheDongleWithoutConfiguration()
    {
        Assert.SkipUnless(CanLink(), "needs Unix paths and symbolic links");
        Acm("ttyACM0", "1-2", "AAA");
        var names = new[] { "/dev/ttyACM0" }.Concat(Enumerable.Range(0, 32).Select(i => "/dev/ttyS" + i)).ToArray();
        var list = Enumerator(names).List();
        Assert.Equal("/dev/ttyACM0", PortSelection.Select(list, null, PortSelection.DefaultUsbIds));
    }

    /// <summary>
    /// The system enumerator dispatches by operating system and still lists names on every platform.
    /// </summary>
    [Fact]
    public void SystemEnumeratorDoesNotThrow() => Assert.NotNull(new SystemPortEnumerator().List());
}
