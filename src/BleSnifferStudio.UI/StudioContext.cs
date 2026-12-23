// What the UI needs from the application: the engine, a few settings, the activity feed and the "save" hook.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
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

    /// <summary>
    /// Writes <paramref name="initial"/> as the startup configuration of one dongle (<c>[sniffer.dongle.initial]</c>);
    /// null writes the shared <c>[sniffer.initial]</c>.
    /// </summary>
    /// <returns>A message for the operator.</returns>
    string Save(JsonObject initial, string? dongle) =>
        dongle is null ? Save(initial) : throw new NotSupportedException("this saver has no dongle selection");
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
/// Puts text on the clipboard of the machine the UI runs on (the desktop shell; a browser uses its own clipboard).
/// </summary>
public interface IClipboardService
{
    /// <summary>
    /// Copies <paramref name="text"/>; false when the clipboard could not be opened.
    /// </summary>
    Task<bool> CopyAsync(string text);
}

/// <summary>
/// What the settings page shows about the access token (never the token itself).
/// </summary>
/// <param name="AuthEnabled">False when no token protects MCP and the UI (<c>--no-auth</c> on loopback, or MCP off).</param>
/// <param name="Source">Short name of the source: environment, file, stored.</param>
/// <param name="Origin">Where it comes from: the variable, the file path (never the value).</param>
/// <param name="Masked">First characters of the token and dots.</param>
/// <param name="CanRegenerate">True for the stored token only.</param>
/// <param name="BlockedReason">Why regenerate is not possible, when it is not.</param>
public sealed record TokenView(bool AuthEnabled, string Source, string Origin, string Masked, bool CanRegenerate, string? BlockedReason);

/// <summary>
/// Token operations for the settings page. Only the UI layer has it: no MCP tool can reach it.
/// </summary>
public interface ITokenAccess
{
    /// <summary>
    /// Counts token changes; a page that started under an older number returns to the login.
    /// </summary>
    int Generation { get; }

    /// <summary>
    /// The facts about the token.
    /// </summary>
    TokenView View();

    /// <summary>
    /// The token itself (for Show and Copy).
    /// </summary>
    string Reveal();

    /// <summary>
    /// A one-time login code for another browser, valid for <paramref name="ttl"/>.
    /// </summary>
    string CreateLoginCode(TimeSpan ttl);

    /// <summary>
    /// A one-time ticket that authorises exactly one regenerate form post (the CSRF token of the form).
    /// </summary>
    string CreateRegenerateTicket();

    /// <summary>
    /// True when the token comes from the environment or a token file and can be copied into the store.
    /// </summary>
    bool CanAdopt { get; }

    /// <summary>
    /// Writes the token in use into the store (it stays the same token). Afterwards the environment variable or the
    /// token file can be removed and every client keeps working.
    /// </summary>
    void Adopt();

    /// <summary>
    /// Replaces the stored token at once (the desktop window has no session cookie to refresh).
    /// </summary>
    void RegenerateNow();
}

/// <summary>
/// One setting as the page shows it.
/// </summary>
/// <param name="Field">The catalog entry.</param>
/// <param name="Value">Current value as text (list: comma separated; Json: compact JSON; Bool: true / false).</param>
/// <param name="Source">Where the value comes from: default, file, or command line / environment.</param>
/// <param name="Locked">Set by the command line or the environment: editing the file would be shadowed.</param>
/// <param name="RestartPending">Saved, but only applied after a restart.</param>
public sealed record FieldView(SettingField Field, string Value, string Source, bool Locked, bool RestartPending);

/// <summary>
/// Everything the settings cards show.
/// </summary>
/// <param name="ConfigPath">The file Save writes (it may not exist yet).</param>
/// <param name="ConfigExists">The file exists.</param>
/// <param name="ConfigReason">Why this file is the one in use (or why none exists).</param>
/// <param name="DataDir">The data directory with token, keys and secrets.</param>
/// <param name="RecordDir">Directory of the recordings (full path).</param>
/// <param name="TokenFile">Path of the stored token file.</param>
/// <param name="Fields">Every setting.</param>
/// <param name="FirstSaveNotice">Warning shown before the first save of a hand-written file (its comments move to <c>.orig</c>), else null.</param>
public sealed record SettingsView(string ConfigPath, bool ConfigExists, string ConfigReason, string DataDir, string RecordDir, string TokenFile,
    IReadOnlyList<FieldView> Fields, string? FirstSaveNotice = null);

/// <summary>
/// Result of saving settings.
/// </summary>
/// <param name="Ok">False: nothing was written (see <paramref name="Message"/>).</param>
/// <param name="Message">What happened, in one or two sentences.</param>
/// <param name="Restart">Ids of the saved settings that need a restart.</param>
public sealed record SaveOutcome(bool Ok, string Message, IReadOnlyList<string> Restart);

/// <summary>
/// Whether an MQTT password exists. The password itself never leaves the host.
/// </summary>
/// <param name="FromEnvironment">It comes from <c>BLE_SNIFFER_MQTT_PASSWORD</c> and cannot be changed here.</param>
/// <param name="Stored">A password is stored by the application.</param>
/// <param name="Unreadable">A stored password exists but cannot be read; the user has to enter it again.</param>
public sealed record MqttPasswordView(bool FromEnvironment, bool Stored, bool Unreadable = false);

/// <summary>
/// Result of the MQTT connection test.
/// </summary>
/// <param name="Ok">The broker accepted the connection.</param>
/// <param name="Message">What happened; never contains the password.</param>
public sealed record ConnectionTestResult(bool Ok, string Message);

/// <summary>
/// Reads and changes the settings. Only the UI layer has it: no MCP tool can reach it.
/// </summary>
public interface ISettingsAccess
{
    /// <summary>
    /// The settings with their sources.
    /// </summary>
    SettingsView View();

    /// <summary>
    /// Validates and saves changed values (id <c>section.key</c> to text), applies what can be applied at once.
    /// </summary>
    /// <param name="values">Submitted values; locked settings are ignored.</param>
    /// <param name="acknowledgedPlainHttp">The operator confirmed that LAN access is plain HTTP.</param>
    Task<SaveOutcome> SaveAsync(IReadOnlyDictionary<string, string> values, bool acknowledgedPlainHttp);

    /// <summary>
    /// Whether an MQTT password is set and where it comes from.
    /// </summary>
    MqttPasswordView MqttPassword();

    /// <summary>
    /// Stores or removes the MQTT password and applies it at once.
    /// </summary>
    /// <param name="password">The new password; null or empty keeps the current one unless <paramref name="remove"/> is set.</param>
    /// <param name="remove">Delete the stored password.</param>
    Task<SaveOutcome> SetMqttPasswordAsync(string? password, bool remove);

    /// <summary>
    /// Connects once to the broker described by the (possibly unsaved) MQTT <paramref name="values"/> and reports.
    /// Nothing is saved or published.
    /// </summary>
    /// <param name="values">The MQTT form values (id to text).</param>
    /// <param name="typedPassword">A password typed in the form, null = the stored one.</param>
    Task<ConnectionTestResult> TestMqttAsync(IReadOnlyDictionary<string, string> values, string? typedPassword);

    /// <summary>
    /// The <c>[[sniffer.dongle]]</c> entries of the config file.
    /// </summary>
    DongleEntriesView DongleEntries() => new([], false);

    /// <summary>
    /// Replaces the <c>[[sniffer.dongle]]</c> entries in the file. Port, serial and label changes of entries that exist already
    /// are applied at once (that dongle only); adding, removing and enabling needs a restart.
    /// </summary>
    Task<SaveOutcome> SaveDonglesAsync(IReadOnlyList<DongleEntry> entries) =>
        Task.FromResult(new SaveOutcome(false, "dongle entries cannot be saved in this session", []));
}

/// <summary>
/// One <c>[[sniffer.dongle]]</c> entry as the Settings page edits it.
/// </summary>
/// <param name="Id">Identifier of the dongle.</param>
/// <param name="Label">Free text.</param>
/// <param name="Serial">USB serial number, or null.</param>
/// <param name="Port">Port name, or null (with no serial: found automatically).</param>
/// <param name="Enabled">False: configured but not opened.</param>
public sealed record DongleEntry(string Id, string Label, string? Serial, string? Port, bool Enabled);

/// <summary>
/// The dongle entries of the config file.
/// </summary>
/// <param name="Entries">The entries in file order.</param>
/// <param name="PortLocked">True when <c>sniffer.port</c> is ignored because entries exist.</param>
public sealed record DongleEntriesView(IReadOnlyList<DongleEntry> Entries, bool PortLocked);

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
/// <param name="MqttStatus">Provider of the MQTT state; it returns null while MQTT is off (MQTT can be switched on at run time).</param>
/// <param name="Saver">Startup configuration persistence.</param>
/// <param name="Files">Local file actions; set by the desktop shell, null in a browser session.</param>
/// <param name="RefreshMs">Refresh period of every live page in milliseconds; null keeps the page's own period. Tests set a
/// huge value so that no refresh tick can re-render a page between a lookup and an event.</param>
/// <param name="Token">Token operations (null without a token service, e.g. in tests).</param>
/// <param name="Clipboard">Native clipboard of the desktop shell; null in a browser session (the page copies in the browser).</param>
/// <param name="Configuration">Settings access (null without a service, e.g. in tests).</param>
/// <param name="Desktop">True in the desktop window: no login, no session cookie.</param>
public sealed record StudioContext(ISnifferEngine Engine, ActivityLog Activity, StudioInfoView Info, Func<JsonObject?>? MqttStatus,
    IStartupConfigSaver? Saver, IFileActions? Files = null, int? RefreshMs = null, ITokenAccess? Token = null,
    IClipboardService? Clipboard = null, bool Desktop = false, ISettingsAccess? Configuration = null);
