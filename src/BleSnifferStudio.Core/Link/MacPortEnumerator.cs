// Serial port discovery on macOS: the callout devices /dev/cu.* and the USB identification from `ioreg`.
//
// `ioreg -r -c IOUSBHostDevice -l -a` prints a property list (XML): an array with one dictionary per USB device; a dictionary
// has the USB properties (idVendor, idProduct, "USB Product Name", "USB Vendor Name", "USB Serial Number") and the
// "IORegistryEntryChildren" array with the nodes below it. The serial port node (IOSerialBSDClient) carries "IOCalloutDevice"
// (/dev/cu.usbmodemXXXX). The parser is a pure function over the text, so it is tested without a Mac.

using System.Diagnostics;
using System.IO.Ports;
using System.Xml.Linq;

namespace BleSnifferStudio.Link;

/// <summary>
/// Lists the callout ports (/dev/cu.*) of a Mac. The matching /dev/tty.* twins are not listed (opening them waits for a carrier).
/// Any failure of ioreg leaves the names without USB ids.
/// </summary>
public sealed class MacPortEnumerator : IPortEnumerator
{
    private const string IoregPath = "/usr/sbin/ioreg";
    private static readonly TimeSpan IoregTimeout = TimeSpan.FromSeconds(3);

    private readonly Func<IReadOnlyList<string>> _names;
    private readonly Func<string?> _ioreg;

    /// <summary>
    /// The real system: names from /dev and System.IO.Ports, ids from /usr/sbin/ioreg.
    /// </summary>
    public MacPortEnumerator() : this(SystemNames, RunIoreg)
    {
    }

    /// <summary>
    /// For tests: fixed port names and a fixed ioreg output.
    /// </summary>
    /// <param name="names">Device names as the system lists them (tty.* entries are dropped here).</param>
    /// <param name="ioreg">The plist text of ioreg, or null when it is not available.</param>
    public MacPortEnumerator(Func<IReadOnlyList<string>> names, Func<string?> ioreg)
    {
        _names = names;
        _ioreg = ioreg;
    }

    /// <inheritdoc />
    public IReadOnlyList<PortInfo> List()
    {
        var names = _names().Where(IsCallout).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (names.Count == 0)
        {
            return [];
        }

        var known = Parse(_ioreg()).GroupBy(p => p.Device, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return names.Select(n => known.TryGetValue(n, out var info) ? info : new PortInfo(n)).ToList();
    }

    // /dev/cu.* only.
    private static bool IsCallout(string device) => Path.GetFileName(device).StartsWith("cu.", StringComparison.Ordinal);

    // Everything below /dev that is a callout device, plus what System.IO.Ports finds.
    private static IReadOnlyList<string> SystemNames()
    {
        var names = new List<string>(SerialPort.GetPortNames());
        try
        {
            names.AddRange(Directory.GetFileSystemEntries("/dev", "cu.*"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // System.IO.Ports alone is enough
        }

        return names;
    }

    // Runs ioreg (fixed path, no shell); null when it is missing, fails or does not answer in time.
    private static string? RunIoreg()
    {
        try
        {
            var start = new ProcessStartInfo(IoregPath) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in new[] { "-r", "-c", "IOUSBHostDevice", "-l", "-a" })
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            // the output may be larger than the pipe buffer: read while waiting
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(IoregTimeout) || !output.Wait(IoregTimeout))
            {
                process.Kill(true);
                return null;
            }

            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The ports with their USB identification found in an ioreg plist; empty for null, empty or malformed text.
    /// </summary>
    /// <param name="plistText">Output of <c>ioreg -r -c IOUSBHostDevice -l -a</c>.</param>
    public static IReadOnlyList<PortInfo> Parse(string? plistText)
    {
        if (string.IsNullOrWhiteSpace(plistText))
        {
            return [];
        }

        try
        {
            // the DOCTYPE of a plist points at apple.com: never resolved (DtdProcessing.Ignore)
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };
            using var reader = System.Xml.XmlReader.Create(new StringReader(plistText), settings);
            var root = XDocument.Load(reader).Root?.Elements().FirstOrDefault();
            var ports = new List<PortInfo>();
            foreach (var node in Dicts(root))
            {
                CollectDevice(node, ports);
            }

            return ports;
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }

    // The dictionaries of an array element, or the dictionary itself.
    private static IEnumerable<Dictionary<string, XElement>> Dicts(XElement? element) => element?.Name.LocalName switch
    {
        "array" => element.Elements("dict").Select(ToMap),
        "dict" => [ToMap(element)],
        _ => [],
    };

    // A plist dict is a flat sequence key, value, key, value ...
    private static Dictionary<string, XElement> ToMap(XElement dict)
    {
        var map = new Dictionary<string, XElement>(StringComparer.Ordinal);
        var items = dict.Elements().ToList();
        for (var i = 0; i + 1 < items.Count; i += 2)
        {
            if (items[i].Name.LocalName == "key")
            {
                map[items[i].Value] = items[i + 1];
            }
        }

        return map;
    }

    // One USB device: its ports are the callout devices of the nodes below it; a node with an own idVendor is another USB device (hub child).
    private static void CollectDevice(Dictionary<string, XElement> device, List<PortInfo> ports)
    {
        var callouts = new List<string>();
        var children = new List<Dictionary<string, XElement>>();
        CollectBelow(device, callouts, children);
        if (callouts.Count > 0 && device.ContainsKey("idVendor"))
        {
            var info = new PortInfo("", Integer(device, "idVendor"), Integer(device, "idProduct"), Text(device, "USB Product Name"),
                Text(device, "USB Vendor Name"), Text(device, "USB Serial Number"));
            ports.AddRange(callouts.Select(c => info with { Device = c }));
        }

        foreach (var child in children)
        {
            CollectDevice(child, ports);
        }
    }

    // Walks the children of a node; collects callout devices, and hands nested USB devices back separately.
    private static void CollectBelow(Dictionary<string, XElement> node, List<string> callouts, List<Dictionary<string, XElement>> nestedDevices)
    {
        if (node.TryGetValue("IOCalloutDevice", out var callout) && callout.Name.LocalName == "string")
        {
            callouts.Add(callout.Value);
        }

        if (!node.TryGetValue("IORegistryEntryChildren", out var children))
        {
            return;
        }

        foreach (var child in Dicts(children))
        {
            if (child.ContainsKey("idVendor"))
            {
                nestedDevices.Add(child);
            }
            else
            {
                CollectBelow(child, callouts, nestedDevices);
            }
        }
    }

    private static int? Integer(Dictionary<string, XElement> map, string key) =>
        map.TryGetValue(key, out var e) && e.Name.LocalName == "integer" && long.TryParse(e.Value, out var v) && v is >= 0 and <= 0xFFFF ? (int)v : null;

    private static string Text(Dictionary<string, XElement> map, string key) =>
        map.TryGetValue(key, out var e) && e.Name.LocalName == "string" ? e.Value.Trim() : "";
}
