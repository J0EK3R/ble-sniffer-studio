// Serial port discovery for the sniffer dongle (port of ports.py): pure selection logic over a list of port infos.
//
// The firmware identifies itself over USB with the product string "XN297L Sniffer"; the vendor / product ids are the
// Zephyr defaults (2FE3:0100, not verified on real hardware - --list-ports shows what the PC reports). Selection
// order: 1. an explicitly configured port, 2. a port whose product string contains "XN297L Sniffer", 3. a port whose
// VID:PID is in the configured list, 4. the only serial port of the system; otherwise PortException lists candidates.

using System.IO.Ports;

namespace BleSnifferStudio.Link;

/// <summary>
/// No (unique) dongle port could be determined.
/// </summary>
public sealed class PortException(string message) : Exception(message);

/// <summary>
/// What the operating system tells about one serial port.
/// </summary>
/// <param name="Device">COM7, /dev/ttyACM0.</param>
/// <param name="Vid">USB vendor id, if known.</param>
/// <param name="Pid">USB product id, if known.</param>
/// <param name="Product">USB product string.</param>
/// <param name="Manufacturer">USB manufacturer string.</param>
/// <param name="Serial">USB serial number string (empty when the port reports none); identifies one physical dongle across replugs.</param>
public sealed record PortInfo(string Device, int? Vid = null, int? Pid = null, string Product = "", string Manufacturer = "", string Serial = "")
{
    /// <summary>
    /// "VID:PID" in upper-case hex, or an empty string for non-USB ports.
    /// </summary>
    public string UsbId => Vid is { } v && Pid is { } p ? $"{v:X4}:{p:X4}" : "";
}

/// <summary>
/// Lists the serial ports of the machine.
/// </summary>
public interface IPortEnumerator
{
    /// <summary>
    /// Enumerates the ports with their USB identification where the platform provides it.
    /// </summary>
    IReadOnlyList<PortInfo> List();
}

/// <summary>
/// Port selection rules.
/// </summary>
public static class PortSelection
{
    /// <summary>
    /// Product string marker of the firmware (compared case-insensitively).
    /// </summary>
    public const string ProductMarker = "xn297l sniffer";

    /// <summary>
    /// Default USB id list.
    /// </summary>
    public static readonly string[] DefaultUsbIds = ["2FE3:0100"];

    /// <summary>
    /// Human readable table for --list-ports and error messages.
    /// </summary>
    public static string Describe(IReadOnlyList<PortInfo> infos) =>
        infos.Count == 0
            ? "no serial ports found"
            : string.Join("\n", infos.Select(p =>
                $"{p.Device}  {(p.UsbId.Length > 0 ? p.UsbId : "-"),-9}  {(p.Manufacturer.Length > 0 ? p.Manufacturer : "-")} / {(p.Product.Length > 0 ? p.Product : "-")}"
                + (p.Serial.Length > 0 ? $"  serial {p.Serial}" : "")));

    /// <summary>
    /// Returns the device name of the dongle; throws <see cref="PortException"/> if it cannot be determined.
    /// </summary>
    public static string Select(IReadOnlyList<PortInfo> infos, string? configured, IEnumerable<string> usbIds)
    {
        if (!string.IsNullOrEmpty(configured))
        {
            return configured;
        }

        var byProduct = infos.Where(p => p.Product.Contains(ProductMarker, StringComparison.OrdinalIgnoreCase)).ToList();
        var wanted = usbIds.Select(i => i.ToUpperInvariant()).ToHashSet();
        var byId = infos.Where(p => wanted.Contains(p.UsbId)).ToList();
        foreach (var group in new[] { byProduct, byId })
        {
            if (group.Count == 1)
            {
                return group[0].Device;
            }

            if (group.Count > 1)
            {
                throw new PortException("several dongles found, set 'port' in the config or use --port:\n" + Describe(group));
            }
        }

        if (infos.Count == 1)
        {
            return infos[0].Device;
        }

        throw new PortException("sniffer dongle not found; set 'port' in the config or use --port. Ports:\n" + Describe(infos));
    }
}

/// <summary>
/// Cross-platform enumerator: port names from System.IO.Ports, USB ids from sysfs on Linux. Windows start projects
/// replace it with a WMI based implementation that also reports the USB ids.
/// </summary>
public sealed class SystemPortEnumerator : IPortEnumerator
{
    /// <inheritdoc />
    public IReadOnlyList<PortInfo> List() =>
        SerialPort.GetPortNames().OrderBy(n => n, StringComparer.Ordinal).Select(Describe).ToList();

    // On Linux the USB device directory above the tty interface holds idVendor, idProduct, product, manufacturer, serial.
    private static PortInfo Describe(string device)
    {
        try
        {
            var link = Path.Combine("/sys/class/tty", Path.GetFileName(device), "device");
            if (!Directory.Exists(link))
            {
                return new PortInfo(device);
            }

            var usb = Path.GetFullPath(Path.Combine(link, ".."));
            return new PortInfo(device, ReadHex(usb, "idVendor"), ReadHex(usb, "idProduct"), ReadText(usb, "product"),
                ReadText(usb, "manufacturer"), ReadText(usb, "serial"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PortInfo(device);
        }
    }

    private static string ReadText(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }

    private static int? ReadHex(string dir, string file) =>
        int.TryParse(ReadText(dir, file), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null;
}
