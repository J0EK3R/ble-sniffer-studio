// A settings service for UI tests: shows the defaults of the model, keeps the values it was given, records every save.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

/// <summary>
/// In-memory <see cref="ISettingsAccess"/>. A successful <see cref="SaveAllAsync"/> stores the values, so the next view shows them.
/// </summary>
/// <param name="lockedId">A setting that is forced by the command line or the environment.</param>
public sealed class FakeSettingsAccess(string lockedId = "") : ISettingsAccess
{
    /// <summary>
    /// A rooted base folder that is valid on every platform (the tests never touch it).
    /// </summary>
    public static readonly string Home = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bss-fake-home"));

    /// <summary>
    /// The folder of the fake config file.
    /// </summary>
    public static readonly string ConfigDir = Path.Combine(Home, ".config", "ble-sniffer-studio");

    /// <summary>
    /// The fake config file.
    /// </summary>
    public static readonly string ConfigFile = Path.Combine(ConfigDir, "config.toml");

    /// <summary>
    /// The fake recording folder.
    /// </summary>
    public static readonly string RecordDir = Path.Combine(Home, "recordings");

    private readonly Dictionary<string, string> _values = SettingsCatalog.Fields.ToDictionary(f => f.Id, f => Text(f));

    /// <summary>The saved dongle entries.</summary>
    public List<DongleEntry> Entries { get; } = [];

    /// <summary>Every change that was sent, oldest first.</summary>
    public List<SettingsChange> Saves { get; } = [];

    /// <summary>What the next save answers (a refusal when not Ok).</summary>
    public SaveOutcome Next { get; set; } = new(true, "Saved to the test file.", []);

    /// <summary>The text of the first-save notice.</summary>
    public string? Notice { get; set; }

    /// <summary>The stored MQTT password (test side only).</summary>
    public string? PasswordSet { get; private set; }

    /// <summary>An unreadable stored password.</summary>
    public bool Unreadable { get; set; }

    /// <summary>The values the last MQTT test received.</summary>
    public Dictionary<string, string>? Tested { get; private set; }

    /// <summary>The password the last MQTT test received.</summary>
    public string? TestedPassword { get; private set; }

    /// <summary>
    /// Changes a value as if the file was edited elsewhere.
    /// </summary>
    public void ChangeInFile(string id, string value) => _values[id] = value;

    /// <inheritdoc />
    public SettingsView View() => new(ConfigFile, false, "no config file yet: it is created here when you save", ConfigDir,
        RecordDir, Path.Combine(ConfigDir, "mcp-token.txt"),
        [.. SettingsCatalog.Fields.Select(f => new FieldView(f, _values[f.Id], f.Id == lockedId ? "command line or environment" : "default", f.Id == lockedId, false))], Notice);

    /// <inheritdoc />
    public Task<SaveOutcome> SaveAsync(IReadOnlyDictionary<string, string> values, bool acknowledgedPlainHttp) =>
        SaveAllAsync(new SettingsChange(values, acknowledgedPlainHttp, null, PasswordAction.None));

    /// <summary>
    /// When set, a save waits for this task before it answers (to look at the page while a save is running).
    /// </summary>
    public Task? Gate { get; set; }

    /// <inheritdoc />
    public async Task<SaveOutcome> SaveAllAsync(SettingsChange change)
    {
        Saves.Add(change);
        if (Gate is not null)
        {
            await Gate;
        }

        return Apply(change);
    }

    private SaveOutcome Apply(SettingsChange change)
    {
        if (!Next.Ok)
        {
            return Next;
        }

        foreach (var (id, value) in change.Values)
        {
            _values[id] = value;
        }

        if (change.Entries is not null)
        {
            Entries.Clear();
            Entries.AddRange(change.Entries);
        }

        if (change.Password.Kind != PasswordActionKind.None)
        {
            PasswordSet = change.Password.Kind == PasswordActionKind.Remove ? null : change.Password.Text;
        }

        return Next;
    }

    /// <inheritdoc />
    public MqttPasswordView MqttPassword() => new(false, PasswordSet is not null, Unreadable);

    /// <inheritdoc />
    public Task<SaveOutcome> SetMqttPasswordAsync(string? password, bool remove) =>
        SaveAllAsync(new SettingsChange(new Dictionary<string, string>(), false, null, remove ? PasswordAction.Remove : PasswordAction.Set(password)));

    /// <inheritdoc />
    public Task<ConnectionTestResult> TestMqttAsync(IReadOnlyDictionary<string, string> values, string? typedPassword)
    {
        Tested = new Dictionary<string, string>(values);
        TestedPassword = typedPassword;
        return Task.FromResult(new ConnectionTestResult(true, "Connected to the test broker."));
    }

    /// <inheritdoc />
    public DongleEntriesView DongleEntries() => new([.. Entries], Entries.Count > 0);

    private static string Text(SettingField f) => f.Get(new Settings()) switch
    {
        null => "",
        JsonArray a => string.Join(", ", a.Select(i => i?.ToString())),
        { } v => v.ToString().ToLowerInvariant() is "true" or "false" ? v.ToString().ToLowerInvariant() : v.ToString(),
    };
}
