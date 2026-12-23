// Product identity shared by every layer (MCP serverInfo, MQTT status, CLI --version, UI footer).

namespace BleSnifferStudio;

/// <summary>
/// Name and version of the application.
/// </summary>
public static class StudioInfo
{
    /// <summary>
    /// Product name, also reported as the MCP <c>serverInfo.name</c> (deviation D1 of the Python bridge).
    /// </summary>
    public const string Name = "ble-sniffer-studio";

    /// <summary>
    /// Application version; kept in sync with <c>Directory.Build.props</c>.
    /// </summary>
    public const string Version = "0.1.0";

    /// <summary>
    /// Version of the Python bridge whose behaviour this application reproduces.
    /// </summary>
    public const string ParityReference = "0.1.1";
}
