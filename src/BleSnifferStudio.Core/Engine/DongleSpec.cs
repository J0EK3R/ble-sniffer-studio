// Description of one dongle the engine drives: who it is and how to find its serial port.

using System.Text.Json.Nodes;
using BleSnifferStudio.Link;

namespace BleSnifferStudio.Engine;

/// <summary>
/// Everything the engine needs to create one <see cref="DongleUnit"/>. Built by the composition root from the settings
/// (or by the compatibility constructor of <see cref="SnifferEngine"/> for the classic single dongle).
/// </summary>
/// <param name="Id">Short identifier (<c>d1</c> for the implicit dongle); appears in MCP, MQTT, the UI and recordings.</param>
/// <param name="Label">Free text shown in the UI (may be empty).</param>
/// <param name="Opener">Opens serial ports for this dongle.</param>
/// <param name="PortSelector">Returns the port name to open; evaluated before every connect attempt (so a new COM number after
/// a replug is found again). Throws <see cref="PortException"/> when no port can be determined.</param>
public sealed record DongleSpec(string Id, string Label, ISerialOpener Opener, Func<string> PortSelector)
{
    /// <summary>
    /// False: configured but not opened (no unit is created for it, it only shows up in <c>list_dongles</c>).
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Start capturing as soon as the dongle is connected.
    /// </summary>
    public bool Autostart { get; init; } = true;

    /// <summary>
    /// Keys of the <c>configure</c> tool applied at startup (already merged over the shared defaults).
    /// </summary>
    public JsonObject Initial { get; init; } = [];

    /// <summary>
    /// The serial number of the port the selector chose last (null when unknown); informational.
    /// </summary>
    public Func<string?>? SerialProvider { get; init; }

    /// <summary>
    /// The port named in the configuration (null when selected by serial number or automatically); informational.
    /// </summary>
    public string? ConfiguredPort { get; init; }

    /// <summary>
    /// The USB serial number named in the configuration (null when selected by port or automatically); informational.
    /// </summary>
    public string? ConfiguredSerial { get; init; }
}
