// What the UI needs from the application: the engine, a few settings, the activity feed and the "save" hook.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.Engine;
using BleSnifferStudio.Firmware;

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
/// What kind of path a dialog asks for.
/// </summary>
public enum PathChoice
{
    /// <summary>An existing file.</summary>
    File,

    /// <summary>A folder.</summary>
    Folder,

    /// <summary>A file that may not exist yet (it is created).</summary>
    SaveFile,
}

/// <summary>
/// The outcome of an action on a path.
/// </summary>
/// <param name="Ok">The file manager was opened.</param>
/// <param name="Message">What to tell the operator when it was not (empty when Ok).</param>
public sealed record FileActionResult(bool Ok, string Message);

/// <summary>
/// Actions on the machine the UI runs on; only the desktop shell offers them (a remote browser must never be able to open windows
/// on this PC, so there is no HTTP or MCP path to this interface).
/// </summary>
public interface IFileActions
{
    /// <summary>
    /// Shows <paramref name="path"/> in the file manager of the operating system.
    /// </summary>
    void ShowInFolder(string path);

    /// <summary>
    /// Opens the file manager at <paramref name="path"/> (a file is selected in its folder, a folder is opened, a missing path opens its
    /// nearest existing parent). Never starts the file itself.
    /// </summary>
    /// <param name="path">An absolute path.</param>
    Task<FileActionResult> OpenLocationAsync(string path)
    {
        ShowInFolder(path);
        return Task.FromResult(new FileActionResult(true, ""));
    }

    /// <summary>
    /// Lets the operator choose a path with the native dialog.
    /// </summary>
    /// <param name="kind">File, folder or a file to create.</param>
    /// <param name="startPath">Where the dialog starts (any path; its nearest existing folder is used), or null.</param>
    /// <returns>The chosen absolute path, or null when the dialog was cancelled or there is none.</returns>
    Task<string?> ChooseAsync(PathChoice kind, string? startPath) => Task.FromResult<string?>(null);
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
    /// True when the web UI asks for the access token (<c>[web] require_login</c>). MCP always needs the token.
    /// </summary>
    bool LoginRequired { get; }

    /// <summary>
    /// True when <c>--require-login</c> forces the login on for this run (it cannot be switched off then).
    /// </summary>
    bool LoginForced { get; }

    /// <summary>
    /// Saves the switch to the config file and applies it at once. The file is written first; when that fails the
    /// exception leaves the running state unchanged.
    /// </summary>
    /// <exception cref="InvalidOperationException">Switching off while forced by the command line.</exception>
    void SetLoginRequired(bool required);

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

    /// <summary>
    /// The address and the payload of the MCP access QR code, chosen on the host (never from the browser address).
    /// Reads the current token, so a regenerated token is in the next answer. Default: not available.
    /// </summary>
    McpAccessView McpAccess() => McpAccessView.None;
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
/// <param name="InvalidId">When a save was refused: the setting that caused it (<c>section.key</c>, <c>dongle:&lt;id&gt;</c> or <c>mqtt.password</c>); null when unknown.</param>
public sealed record SaveOutcome(bool Ok, string Message, IReadOnlyList<string> Restart, string? InvalidId = null);

/// <summary>
/// What a save does with the MQTT password. The text never appears in <see cref="ToString"/> (so no log or message can leak it).
/// </summary>
public sealed class PasswordAction
{
    private PasswordAction(PasswordActionKind kind, string? text) => (Kind, Text) = (kind, text);

    /// <summary>Leave the password as it is.</summary>
    public static PasswordAction None { get; } = new(PasswordActionKind.None, null);

    /// <summary>Delete the stored password.</summary>
    public static PasswordAction Remove { get; } = new(PasswordActionKind.Remove, null);

    /// <summary>
    /// Store a new password; an empty text means no change.
    /// </summary>
    public static PasswordAction Set(string? text) => string.IsNullOrEmpty(text) ? None : new(PasswordActionKind.Set, text);

    /// <summary>What to do.</summary>
    public PasswordActionKind Kind { get; }

    /// <summary>The new password for <see cref="PasswordActionKind.Set"/>, else null.</summary>
    public string? Text { get; }

    /// <inheritdoc />
    public override string ToString() => $"PasswordAction({Kind})";
}

/// <summary>
/// The three things a save can do with the MQTT password.
/// </summary>
public enum PasswordActionKind
{
    /// <summary>No change.</summary>
    None,

    /// <summary>Store a new password.</summary>
    Set,

    /// <summary>Delete the stored password.</summary>
    Remove,
}

/// <summary>
/// Everything one press of Save changes: settings, dongle entries and the MQTT password, written together or not at all.
/// </summary>
/// <param name="Values">Submitted values (id <c>section.key</c> to text); locked settings are ignored.</param>
/// <param name="AcknowledgedPlainHttp">The operator confirmed that LAN access is plain HTTP.</param>
/// <param name="Entries">The complete list of dongle entries, or null to leave the entries untouched.</param>
/// <param name="Password">What to do with the MQTT password.</param>
public sealed record SettingsChange(IReadOnlyDictionary<string, string> Values, bool AcknowledgedPlainHttp, IReadOnlyList<DongleEntry>? Entries, PasswordAction Password);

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
    /// Validates everything first and only then writes: settings, dongle entries and the MQTT password in one go. An invalid
    /// part writes nothing and applies nothing (<see cref="SaveOutcome.InvalidId"/> names it). The default calls the single
    /// operations one after the other (enough for fakes).
    /// </summary>
    /// <param name="change">What the operator changed.</param>
    async Task<SaveOutcome> SaveAllAsync(SettingsChange change)
    {
        var outcome = await SaveAsync(change.Values, change.AcknowledgedPlainHttp);
        if (outcome.Ok && change.Entries is not null)
        {
            outcome = await SaveDonglesAsync(change.Entries);
        }

        if (outcome.Ok && change.Password.Kind != PasswordActionKind.None)
        {
            outcome = await SetMqttPasswordAsync(change.Password.Text, change.Password.Kind == PasswordActionKind.Remove);
        }

        return outcome;
    }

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
/// One dongle as the Firmware card shows it.
/// </summary>
/// <param name="Id">Identifier of the dongle.</param>
/// <param name="Label">Free text of the configuration.</param>
/// <param name="Port">Serial port in use, or null.</param>
/// <param name="Version">Installed firmware version, or null when unknown.</param>
/// <param name="Link">Link state (connected, disconnected, released).</param>
/// <param name="SupportsCommand">The firmware can enter its bootloader by command (otherwise the button is needed).</param>
/// <param name="Capturing">The dongle is capturing now.</param>
public sealed record FirmwareDongleView(string Id, string Label, string? Port, string? Version, string Link, bool SupportsCommand, bool Capturing);

/// <summary>
/// A release found on the server.
/// </summary>
/// <param name="Version">Firmware version.</param>
/// <param name="Prerelease">Marked as pre-release.</param>
/// <param name="Downloaded">A verified copy is stored on this computer.</param>
public sealed record FirmwareReleaseView(string Version, bool Prerelease, bool Downloaded);

/// <summary>
/// The result of the last "Check for updates".
/// </summary>
/// <param name="At">When it was done.</param>
/// <param name="Releases">The releases offered (newest first), empty when none.</param>
/// <param name="Message">What to tell the user (also an error text).</param>
/// <param name="Hint">What the user can do about an error, or null.</param>
public sealed record FirmwareCheckView(DateTimeOffset At, IReadOnlyList<FirmwareReleaseView> Releases, string Message, string? Hint);

/// <summary>
/// A verified firmware file that can be flashed.
/// </summary>
/// <param name="Id">Identifier (the version, or <c>local-...</c> for a file the user supplied).</param>
/// <param name="Version">The version when known (a local file has none), else null.</param>
/// <param name="Source">Where it came from: GitHub, stored, or local file.</param>
/// <param name="FileName">The file name.</param>
/// <param name="Sha256">SHA-256 of the file (to compare by hand).</param>
/// <param name="Blocks">Number of UF2 blocks.</param>
/// <param name="Range">The flash range, for example <c>0x1000-0xCC00</c>.</param>
/// <param name="Path">Where a copy is stored on this computer, or null.</param>
/// <param name="HasCommand">The firmware supports the bootloader command (a hint for the user only).</param>
public sealed record FirmwarePackageView(string Id, string? Version, string Source, string FileName, string Sha256, int Blocks, string Range, string? Path, bool HasCommand);

/// <summary>
/// A failed firmware operation as the card shows it.
/// </summary>
/// <param name="Code">The reason.</param>
/// <param name="Message">What happened.</param>
/// <param name="Hint">What the user can do.</param>
public sealed record FirmwareFailureView(FirmwareError Code, string Message, string Hint);

/// <summary>
/// The late outcome of a flash that ended with "the dongle did not come back": the dongle of that run connected afterwards.
/// </summary>
/// <param name="NewVersion">The version the dongle reports now.</param>
/// <param name="Matches">The version is the expected one (a local file has none: then it differs from the old version).</param>
public sealed record FirmwareLateView(string? NewVersion, bool Matches);

/// <summary>
/// The running or last flash.
/// </summary>
/// <param name="DongleId">The dongle.</param>
/// <param name="PackageId">The file.</param>
/// <param name="Running">Still in progress.</param>
/// <param name="Steps">What happened so far, oldest first.</param>
/// <param name="Current">The step that is active, null when not started or finished.</param>
/// <param name="Failure">Why it failed, or null.</param>
/// <param name="Result">The outcome of a success, or null.</param>
/// <param name="OldVersion">The version the dongle ran before the flash.</param>
/// <param name="ExpectedVersion">The version the file should bring, null for a local file.</param>
/// <param name="Late">The dongle came back after the time limit (only after a "did not come back" failure), or null.</param>
public sealed record FirmwareRunView(string DongleId, string PackageId, bool Running, IReadOnlyList<FlashProgress> Steps, FlashStep? Current,
    FirmwareFailureView? Failure, FlashResult? Result, string? OldVersion = null, string? ExpectedVersion = null, FirmwareLateView? Late = null);

/// <summary>
/// Everything the Firmware card shows.
/// </summary>
/// <param name="Dongles">The enabled dongles.</param>
/// <param name="StudioVersion">Version of this studio.</param>
/// <param name="Prereleases">Pre-releases are offered.</param>
/// <param name="Check">The last check, or null before the first one.</param>
/// <param name="Packages">Files that can be flashed (stored, downloaded, local).</param>
/// <param name="Run">The running or last flash, or null.</param>
/// <param name="Busy">An operation is running (no second one starts).</param>
/// <param name="SavedFolder">The folder the downloads are kept in.</param>
public sealed record FirmwareView(IReadOnlyList<FirmwareDongleView> Dongles, string StudioVersion, bool Prereleases, FirmwareCheckView? Check,
    IReadOnlyList<FirmwarePackageView> Packages, FirmwareRunView? Run, bool Busy, string SavedFolder);

/// <summary>
/// The answer to a firmware action.
/// </summary>
/// <param name="Ok">The action was done (or started).</param>
/// <param name="Message">What happened.</param>
/// <param name="Hint">What the user can do, when it failed.</param>
public sealed record FirmwareOutcome(bool Ok, string Message, string? Hint = null);

/// <summary>
/// Checks, downloads and flashes the dongle firmware. Only the UI layer has it: no MCP tool and no MQTT topic can reach it, and
/// nothing here runs without a click (except an opted-in check at start, which never flashes).
/// </summary>
public interface IFirmwareAccess
{
    /// <summary>
    /// A snapshot of the state (cheap; the card polls it).
    /// </summary>
    FirmwareView View();

    /// <summary>
    /// Asks the server for releases (the only call that uses the network besides <see cref="DownloadAsync"/>).
    /// </summary>
    Task<FirmwareOutcome> CheckAsync(CancellationToken ct = default);

    /// <summary>
    /// Downloads, verifies and stores one release found by the last check.
    /// </summary>
    /// <param name="version">The version to download.</param>
    /// <param name="ct">Cancels the download.</param>
    Task<FirmwareOutcome> DownloadAsync(string version, CancellationToken ct = default);

    /// <summary>
    /// Takes a local <c>.uf2</c> file (uploaded by the user) after the same structure, family and range checks.
    /// </summary>
    /// <param name="fileName">Name of the file as the user has it.</param>
    /// <param name="content">The file content (at most 1 MiB are read).</param>
    /// <param name="ct">Cancels the reading.</param>
    Task<FirmwareOutcome> ImportAsync(string fileName, Stream content, CancellationToken ct = default);

    /// <summary>
    /// Starts flashing <paramref name="packageId"/> onto one dongle; the work goes on in the background (a closed browser tab
    /// does not interrupt a flash), progress is in <see cref="View"/>.
    /// </summary>
    /// <param name="dongleId">The dongle.</param>
    /// <param name="packageId">One of <see cref="FirmwareView.Packages"/>.</param>
    FirmwareOutcome StartFlash(string dongleId, string packageId);

    /// <summary>
    /// Cancels a running flash; only possible until the copy starts.
    /// </summary>
    void CancelFlash();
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
/// <param name="MqttStatus">Provider of the MQTT state; it returns null while MQTT is off (MQTT can be switched on at run time).</param>
/// <param name="Saver">Startup configuration persistence.</param>
/// <param name="Files">Local file actions; set by the desktop shell, null in a browser session.</param>
/// <param name="RefreshMs">Refresh period of every live page in milliseconds; null keeps the page's own period. Tests set a
/// huge value so that no refresh tick can re-render a page between a lookup and an event.</param>
/// <param name="Token">Token operations (null without a token service, e.g. in tests).</param>
/// <param name="Clipboard">Native clipboard of the desktop shell; null in a browser session (the page copies in the browser).</param>
/// <param name="Configuration">Settings access (null without a service, e.g. in tests).</param>
/// <param name="Desktop">True in the desktop window: no login, no session cookie.</param>
/// <param name="Firmware">Firmware update (null without a service, e.g. in tests).</param>
public sealed record StudioContext(ISnifferEngine Engine, ActivityLog Activity, StudioInfoView Info, Func<JsonObject?>? MqttStatus,
    IStartupConfigSaver? Saver, IFileActions? Files = null, int? RefreshMs = null, ITokenAccess? Token = null,
    IClipboardService? Clipboard = null, bool Desktop = false, ISettingsAccess? Configuration = null, IFirmwareAccess? Firmware = null);
