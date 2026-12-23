// What the UI needs from the application: the engine, a few settings, the activity feed and the "save" hook.

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;

namespace BleSnifferStudio.UI;

/// <summary>
/// Persists the startup configuration chosen in the UI (the Host implements it, a test can fake it).
/// </summary>
public interface IStartupConfigSaver
{
    /// <summary>
    /// Writes <paramref name="initial"/> as <c>[sniffer.initial]</c>; the previous file is copied to <c>&lt;file&gt;.bak</c> first.
    /// </summary>
    /// <returns>A message for the operator (path written, backup path).</returns>
    string Save(JsonObject initial);
}

/// <summary>
/// Actions on the machine the UI runs on; only the desktop shell offers them (a browser downloads files instead).
/// </summary>
public interface IFileActions
{
    /// <summary>
    /// Shows <paramref name="path"/> in the file manager of the operating system.
    /// </summary>
    void ShowInFolder(string path);
}

/// <summary>
/// Facts about the running application shown on the status page.
/// </summary>
/// <param name="McpUrl">URL of the MCP endpoint, null when MCP is off.</param>
/// <param name="AuthRequired">True when a token protects MCP and the web UI.</param>
/// <param name="ListenerNote">Free text about the listener (bind address).</param>
/// <param name="RecordDir">Directory with recordings.</param>
/// <param name="ConfigPath">Config file used (or that Save would create), null if unknown.</param>
public sealed record StudioInfoView(string? McpUrl, bool AuthRequired, string ListenerNote, string RecordDir, string? ConfigPath);

/// <summary>
/// Everything a page may use. Pages never touch the host directly, so MCP and UI cannot diverge.
/// </summary>
/// <param name="Engine">The capture engine.</param>
/// <param name="Activity">Recent MCP calls and log lines.</param>
/// <param name="Info">Static facts about the application.</param>
/// <param name="MqttStatus">Provider of the MQTT state, null when MQTT is off.</param>
/// <param name="Saver">Startup configuration persistence.</param>
/// <param name="Files">Local file actions; set by the desktop shell, null in a browser session.</param>
/// <param name="RefreshMs">Refresh period of every live page in milliseconds; null keeps the page's own period. Tests set a
/// huge value so that no refresh tick can re-render a page between a lookup and an event.</param>
public sealed record StudioContext(ISnifferEngine Engine, ActivityLog Activity, StudioInfoView Info, Func<JsonObject>? MqttStatus,
    IStartupConfigSaver? Saver, IFileActions? Files = null, int? RefreshMs = null);
