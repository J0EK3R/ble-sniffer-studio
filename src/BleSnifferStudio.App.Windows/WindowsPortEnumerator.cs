// Serial port enumeration with USB ids on Windows (WMI), used for auto-detecting the dongle.

using System.Management;
using System.Text.RegularExpressions;
using BleSnifferStudio.Link;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Lists COM ports with VID, PID and product name from the Windows device registry.
/// </summary>
public sealed partial class WindowsPortEnumerator : IPortEnumerator
{
    // "USB Serial Device (COM7)" -> COM7
    [GeneratedRegex(@"\((COM\d+)\)")]
    private static partial Regex ComName();

    // "USB\VID_2FE3&PID_0100\..." -> 2FE3 / 0100
    [GeneratedRegex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex UsbId();

    /// <inheritdoc />
    public IReadOnlyList<PortInfo> List()
    {
        var ports = new List<PortInfo>();
        try
        {
            using var search = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, Manufacturer FROM Win32_PnPEntity WHERE Name LIKE '%(COM%)'");
            foreach (var entity in search.Get().Cast<ManagementObject>())
            {
                var name = entity["Name"]?.ToString() ?? "";
                var com = ComName().Match(name);
                if (!com.Success)
                {
                    continue;
                }

                var id = UsbId().Match(entity["PNPDeviceID"]?.ToString() ?? "");
                ports.Add(new PortInfo(com.Groups[1].Value,
                    id.Success ? Convert.ToInt32(id.Groups[1].Value, 16) : null,
                    id.Success ? Convert.ToInt32(id.Groups[2].Value, 16) : null,
                    name[..name.LastIndexOf('(')].Trim(), entity["Manufacturer"]?.ToString() ?? ""));
            }
        }
        catch (ManagementException)
        {
            // WMI unavailable: fall back to plain port names without USB ids
        }

        return ports.Count > 0 ? ports.OrderBy(p => p.Device, StringComparer.Ordinal).ToList() : new SystemPortEnumerator().List();
    }
}
