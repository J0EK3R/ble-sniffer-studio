// Serial port discovery on Linux: port names from System.IO.Ports, USB identification from sysfs.
//
// /sys/class/tty/<name> is a symlink to the real tty directory; its "device" link points at the USB *interface* (cdc-acm:
// ttyACM) or at the usb-serial port one level deeper (ttyUSB). The USB device directory with idVendor / idProduct /
// product / manufacturer / serial is above that, so the real path of the link is resolved first and the parents are
// walked until idVendor exists. (A lexical "<link>/.." does not work: it collapses back into /sys/class/tty.)

using System.Globalization;
using System.IO.Ports;

namespace BleSnifferStudio.Link;

/// <summary>
/// Lists the serial ports of a Linux machine with their USB ids. Phantom "ttyS*" entries (the kernel creates 32 without hardware)
/// are hidden, so that the automatic selection "the only serial port" works on desktops.
/// </summary>
public sealed class LinuxPortEnumerator : IPortEnumerator
{
    // The USB device is at most this many parents above the directory the device link points at (interface, usb-serial port).
    private const int MaxParents = 5;

    // Symbolic links followed per path (the kernel allows 40 too).
    private const int MaxLinkHops = 40;

    private readonly string _sysRoot;
    private readonly Func<IReadOnlyList<string>> _names;

    /// <summary>
    /// The real system: /sys and the ports System.IO.Ports finds.
    /// </summary>
    public LinuxPortEnumerator() : this("/sys", () => SerialPort.GetPortNames())
    {
    }

    /// <summary>
    /// For tests: another sysfs root and a fixed list of port names.
    /// </summary>
    /// <param name="sysRoot">Directory that plays the role of /sys.</param>
    /// <param name="names">Device names (/dev/ttyACM0).</param>
    public LinuxPortEnumerator(string sysRoot, Func<IReadOnlyList<string>> names)
    {
        _sysRoot = sysRoot;
        _names = names;
    }

    /// <inheritdoc />
    public IReadOnlyList<PortInfo> List() =>
        _names().OrderBy(n => n, StringComparer.Ordinal).Where(n => !IsPhantom(n)).Select(Describe).ToList();

    // A ttyS entry without a "device" link has no hardware behind it.
    private bool IsPhantom(string device)
    {
        var name = Path.GetFileName(device);
        return name.StartsWith("ttyS", StringComparison.Ordinal) && !Exists(Path.Combine(_sysRoot, "class", "tty", name, "device"));
    }

    // Name only when the kernel has no USB device for the port or sysfs cannot be read.
    private PortInfo Describe(string device)
    {
        try
        {
            var link = Path.Combine(_sysRoot, "class", "tty", Path.GetFileName(device), "device");
            if (!Exists(link))
            {
                return new PortInfo(device);
            }

            var usb = FindUsbDevice(RealPath(link));
            return usb is null
                ? new PortInfo(device)
                : new PortInfo(device, ReadHex(usb, "idVendor"), ReadHex(usb, "idProduct"), ReadText(usb, "product"),
                    ReadText(usb, "manufacturer"), ReadText(usb, "serial"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PortInfo(device);
        }
    }

    // The first directory from <start> upwards that has idVendor; null when there is none within reach or the walk leaves sysfs.
    private string? FindUsbDevice(string start)
    {
        var dir = start;
        var sysRoot = RealPath(_sysRoot);
        for (var i = 0; i <= MaxParents && dir is not null; i++)
        {
            if (File.Exists(Path.Combine(dir, "idVendor")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
            if (dir is not null && !IsWithin(dir, sysRoot))
            {
                return null;
            }
        }

        return null;
    }

    // True when path is root itself or below it (a separator boundary: "/sysX" is not inside "/sys").
    private static bool IsWithin(string path, string root) =>
        path == root || path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal);

    // True for a file or directory, also through a symlink (a dangling link does not exist).
    private static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    /// <summary>
    /// The path with every symbolic link in it resolved (relative targets against the directory of the link). Unlike
    /// <see cref="Path.GetFullPath(string)"/> this follows the links, so ".." means the parent of the real directory.
    /// </summary>
    /// <param name="path">An absolute path.</param>
    internal static string RealPath(string path)
    {
        var pending = new Stack<string>(SplitPath(path).Reverse());
        var current = Path.GetPathRoot(path) ?? "/";
        var hops = 0;
        while (pending.Count > 0)
        {
            var part = pending.Pop();
            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Combine(current, part);
            var target = new FileInfo(next).LinkTarget;
            if (target is null)
            {
                current = next;
                continue;
            }

            if (++hops > MaxLinkHops)
            {
                throw new IOException("too many levels of symbolic links: " + path);
            }

            // an absolute target starts again at the root, a relative one continues in the directory of the link
            if (Path.IsPathRooted(target))
            {
                current = Path.GetPathRoot(target) ?? "/";
            }

            foreach (var inner in SplitPath(target).Reverse())
            {
                pending.Push(inner);
            }
        }

        return current;
    }

    // The path elements without the root and without empty or "." elements.
    private static IEnumerable<string> SplitPath(string path) =>
        path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".");

    private static string ReadText(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }

    private static int? ReadHex(string dir, string file) =>
        int.TryParse(ReadText(dir, file), NumberStyles.HexNumber, null, out var v) ? v : null;
}
