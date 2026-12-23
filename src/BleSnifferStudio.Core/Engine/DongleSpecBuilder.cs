// Turns the settings into the dongle descriptions of the engine.
//
// Without [[sniffer.dongle]] entries the result is the classic single dongle d1: it is selected exactly as before
// (PortSelection.Select over [sniffer] port and usb_ids), so every behaviour and error text of a single dongle setup stays.
// With entries each one becomes a spec; the selectors read the entry from the settings object on every connect attempt, so
// a port, serial or label changed on the Settings page applies by reconnecting that dongle only.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Link;

namespace BleSnifferStudio.Engine;

/// <summary>
/// Builds <see cref="DongleSpec"/> lists from <see cref="Settings"/>.
/// </summary>
public static class DongleSpecBuilder
{
    /// <summary>
    /// Creates the specs for <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">Effective settings (read again on every connect attempt).</param>
    /// <param name="opener">Opens the serial ports.</param>
    /// <param name="ports">Lists the serial ports.</param>
    /// <param name="claims">Port ownership shared by all selectors.</param>
    public static IReadOnlyList<DongleSpec> Build(Settings settings, ISerialOpener opener, IPortEnumerator ports, PortClaims claims)
    {
        var sniffer = settings.Sniffer;
        if (sniffer.Dongles.Count == 0)
        {
            return
            [
                new DongleSpec(SnifferEngine.DefaultDongleId, "", opener, () => PortSelection.Select(ports.List(), sniffer.Port, sniffer.UsbIds))
                {
                    Autostart = sniffer.Autostart, Initial = sniffer.Initial, ConfiguredPort = sniffer.Port,
                },
            ];
        }

        return [.. sniffer.Dongles.Select(entry => SpecOf(settings, entry.Id, opener, ports, claims))];
    }

    // The spec of one entry; the entry itself is looked up by id whenever the selector runs.
    private static DongleSpec SpecOf(Settings settings, string id, ISerialOpener opener, IPortEnumerator ports, PortClaims claims)
    {
        var entry = settings.Sniffer.Dongles.First(d => d.Id == id);
        string? serial = null; // serial number of the port selected last
        string Select()
        {
            var current = settings.Sniffer.Dongles.FirstOrDefault(d => d.Id == id) ?? entry;
            var infos = ports.List();
            // with one entry the classic [sniffer] port still names the dongle of an entry that names none itself
            var own = new PortSelection.Pin(current.Port ?? (settings.Sniffer.Dongles.Count == 1 && current.Serial is null ? settings.Sniffer.Port : null), current.Serial);
            var others = settings.Sniffer.Dongles.Where(d => d.Id != id).Select(d => new PortSelection.Pin(d.Port, d.Serial));
            var port = PortSelection.SelectFor(infos, own, settings.Sniffer.UsbIds, id, others, claims);
            serial = infos.FirstOrDefault(p => string.Equals(p.Device, port, StringComparison.OrdinalIgnoreCase))?.Serial is { Length: > 0 } s ? s : null;
            return port;
        }

        var initial = (JsonObject)settings.Sniffer.Initial.DeepClone();
        foreach (var (key, value) in entry.Initial)
        {
            initial[key] = value?.DeepClone(); // the dongle's own keys win over the shared defaults
        }

        return new DongleSpec(entry.Id, entry.Label, opener, Select)
        {
            Enabled = entry.Enabled, Autostart = entry.Autostart ?? settings.Sniffer.Autostart, Initial = initial,
            ConfiguredPort = entry.Port, ConfiguredSerial = entry.Serial, SerialProvider = () => serial,
        };
    }
}
