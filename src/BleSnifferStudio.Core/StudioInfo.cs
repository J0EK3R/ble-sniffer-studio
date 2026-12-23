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
    /// Application version, read from the assembly so <c>Directory.Build.props</c> is the only place to edit.
    /// </summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>
    /// Version of the Python bridge whose behaviour this application reproduces.
    /// </summary>
    public const string ParityReference = "0.1.1";

    /// <summary>
    /// Reads the three-part semantic version the build stamped into this assembly.
    /// </summary>
    private static string ReadVersion()
    {
        var v = typeof(StudioInfo).Assembly.GetName().Version!;
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
