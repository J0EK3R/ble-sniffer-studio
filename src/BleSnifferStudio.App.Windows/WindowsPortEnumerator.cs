// Serial port enumeration with USB ids on Windows (WMI), used for auto-detecting the dongle.

using System.Management;
using System.Text.RegularExpressions;
using BleSnifferStudio.Link;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// Lists COM ports with VID, PID and product name from the Windows device registry.
/// </summary>
/// <param name="loggers">Where problems are logged (debug / warning); none when null.</param>
public sealed partial class WindowsPortEnumerator(ILoggerFactory? loggers = null) : IPortEnumerator
{
    // Logger of this enumerator; a null logger never writes.
    private readonly ILogger _log = loggers?.CreateLogger("ports") ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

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
            // DeviceID is the key property of Win32_PnPEntity: without it the objects have no path and InvokeMethod
            // (used for the serial number of composite devices) fails with InvalidOperationException.
            using var search = new ManagementObjectSearcher("SELECT DeviceID, Name, PNPDeviceID, Manufacturer FROM Win32_PnPEntity WHERE Name LIKE '%(COM%)'");
            foreach (var entity in search.Get().Cast<ManagementObject>())
            {
                using var _ = entity; // WMI objects are COM backed: release each one
                var name = entity["Name"]?.ToString() ?? "";
                var com = ComName().Match(name);
                if (!com.Success)
                {
                    continue;
                }

                var instanceId = entity["PNPDeviceID"]?.ToString() ?? "";
                var id = UsbId().Match(instanceId);
                ports.Add(new PortInfo(com.Groups[1].Value,
                    id.Success ? Convert.ToInt32(id.Groups[1].Value, 16) : null,
                    id.Success ? Convert.ToInt32(id.Groups[2].Value, 16) : null,
                    name[..name.LastIndexOf('(')].Trim(), entity["Manufacturer"]?.ToString() ?? "", SerialOf(entity, instanceId)));
            }
        }
        catch (Exception ex) when (ex is ManagementException or InvalidOperationException or InvalidCastException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // WMI unavailable or misbehaving: fall back to plain port names without USB ids. Listing must never keep the dongle from connecting.
            _log.LogWarning(ex, "WMI port listing failed, using plain port names");
            ports.Clear(); // a half read list would hide ports
        }

        return ports.Count > 0 ? ports.OrderBy(p => p.Device, StringComparer.Ordinal).ToList() : new SystemPortEnumerator().List();
    }

    // The USB serial number of a port: the last part of its own instance id, or - for a function of a composite device - of its
    // parent's. Any failure only means "no serial number" (the dongle is then identified by its port name).
    private string SerialOf(ManagementObject entity, string instanceId)
    {
        try
        {
            if (!UsbSerial.IsCompositeFunction(instanceId))
            {
                return UsbSerial.FromInstanceId(instanceId);
            }

            var args = new object?[] { new[] { ParentKey }, null };
            // args are positional in the order of the WMI method signature: [0] = keys (in), [1] = properties (out)
            entity.InvokeMethod("GetDeviceProperties", args);
            if (args[1] is not ManagementBaseObject[] properties)
            {
                return ""; // no properties returned: no serial
            }

            try
            {
                return UsbSerial.FromInstanceId(properties.FirstOrDefault(p => p["KeyName"]?.ToString() == ParentKey)?["Data"]?.ToString());
            }
            finally
            {
                foreach (var property in properties)
                {
                    property.Dispose(); // the returned objects are COM backed as well
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or InvalidOperationException or InvalidCastException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // only "no serial number": the port stays usable by name
            _log.LogDebug(ex, "serial number of {Instance} not readable", instanceId);
            return "";
        }
    }

    // Property key of the parent device id.
    private const string ParentKey = "DEVPKEY_Device_Parent";
}
