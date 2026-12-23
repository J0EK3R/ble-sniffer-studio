// The edit state of the Settings page: one draft for every setting, the dongle entries and the MQTT password.
//
// One scope (= one browser tab, or the desktop window) owns one draft. It outlives the single node of the tree, so a change in
// one area is kept when the user opens another one, and one Save writes everything. The draft only ever holds what the
// operator typed; the baseline is what the service reports. A typed password lives here and nowhere else: it is not put
// into any markup, message or log, and it is dropped on save, discard and with the scope.

using BleSnifferStudio.Config;

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// A dongle entry while it is edited. Every change tells the draft, so the save bar follows without the dongle list re-rendering the page.
/// </summary>
public sealed class EntryEdit
{
    private readonly Action _changed;
    private string _label;
    private string? _serial;
    private string? _port;
    private bool _enabled;

    /// <summary>
    /// Creates an edit object.
    /// </summary>
    /// <param name="entry">The values to start from.</param>
    /// <param name="changed">Called after every change.</param>
    public EntryEdit(DongleEntry entry, Action changed)
    {
        (Id, _label, _serial, _port, _enabled) = (entry.Id, entry.Label, entry.Serial, entry.Port, entry.Enabled);
        _changed = changed;
    }

    /// <summary>The identifier of the dongle (fixed).</summary>
    public string Id { get; }

    /// <summary>Free text.</summary>
    public string Label { get => _label; set => Set(ref _label, value ?? ""); }

    /// <summary>USB serial number.</summary>
    public string? Serial { get => _serial; set => Set(ref _serial, value); }

    /// <summary>Port name.</summary>
    public string? Port { get => _port; set => Set(ref _port, value); }

    /// <summary>False: configured but not opened.</summary>
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

    /// <summary>
    /// The entry as the service takes it.
    /// </summary>
    public DongleEntry ToEntry() => new(Id, Label, Serial, Port, Enabled);

    private void Set<T>(ref T field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            _changed();
        }
    }
}

/// <summary>
/// The shared edit state of the Settings page (see the file header).
/// </summary>
/// <param name="studio">The application services.</param>
public sealed class SettingsDraft(StudioContext studio)
{
    private SettingsView? _view;
    private Dictionary<string, string> _baseValues = [];
    private List<DongleEntry> _baseEntries = [];
    private string _signature = "";
    private string? _typedPassword;

    /// <summary>
    /// Raised after every change of the draft (the page re-renders).
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The settings service, null in a session without one (tests, simple hosts).
    /// </summary>
    public ISettingsAccess? Access => studio.Configuration;

    /// <summary>
    /// What the service reported last (sources, locked flags, paths); null without a service.
    /// </summary>
    public SettingsView? View => _view;

    /// <summary>
    /// The current text of every setting, by id (all settings, whatever is visible).
    /// </summary>
    public Dictionary<string, string> Values { get; private set; } = [];

    /// <summary>
    /// The dongle entries being edited.
    /// </summary>
    public List<EntryEdit> Entries { get; private set; } = [];

    /// <summary>
    /// The operator confirmed that LAN access is plain HTTP.
    /// </summary>
    public bool AcknowledgedPlainHttp { get; set; }

    /// <summary>
    /// True when the stored password is to be deleted with the next save.
    /// </summary>
    public bool RemovePassword { get; private set; }

    /// <summary>
    /// A save is running.
    /// </summary>
    public bool Saving { get; private set; }

    /// <summary>
    /// Settings that were changed in the file (another tab, a text editor) while this draft holds a different edit of them:
    /// id to the new value of the file.
    /// </summary>
    public Dictionary<string, string> ChangedElsewhere { get; } = [];

    /// <summary>
    /// The dongle list in the file changed while the entries are being edited.
    /// </summary>
    public bool EntriesChangedElsewhere { get; private set; }

    /// <summary>
    /// The password the operator typed (null = none). It is never rendered; only the test connection and the save read it.
    /// </summary>
    public string? TypedPassword
    {
        get => _typedPassword;
        set
        {
            _typedPassword = string.IsNullOrEmpty(value) ? null : value;
            if (_typedPassword is not null)
            {
                RemovePassword = false; // typing a new one replaces a pending removal
            }

            Raise();
        }
    }

    /// <summary>
    /// Tells whether a text looks like a serial port name (<c>COM8</c>, <c>/dev/ttyACM0</c>, <c>\\.\COM8</c>) and so does not belong into the serial field.
    /// </summary>
    internal static bool LooksLikePort(string? text) =>
        text is { Length: > 0 } && System.Text.RegularExpressions.Regex.IsMatch(text.Trim(), @"^(COM\d+|/dev/\S+|\\\\\.\\\S+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Checks what the service cannot know: a port name in the serial field of an entry. Null = fine; otherwise the message and the
    /// id (<c>dongle:&lt;id&gt;</c>) of the entry at fault.
    /// </summary>
    public (string Message, string Id)? ClientCheck() =>
        Entries.FirstOrDefault(e => LooksLikePort(e.Serial)) is { } wrong
            ? ($"Entry {wrong.Id}: \"{wrong.Serial!.Trim()}\" is a port name, not a serial number. Put it into the port field and leave the serial empty.", "dongle:" + wrong.Id)
            : null;

    /// <summary>
    /// Takes the state from the service; edits are dropped. Called once when the scope starts, after a save and by <see cref="Discard"/>.
    /// </summary>
    public void Load()
    {
        _view = Access?.View();
        _baseValues = _view?.Fields.ToDictionary(f => f.Field.Id, f => f.Value) ?? [];
        Values = new Dictionary<string, string>(_baseValues);
        _baseEntries = [.. Access?.DongleEntries().Entries ?? []];
        Entries = [.. _baseEntries.Select(e => new EntryEdit(e, Raise))];
        _signature = Signature();
        (_typedPassword, RemovePassword, AcknowledgedPlainHttp, EntriesChangedElsewhere) = (null, false, false, false);
        ChangedElsewhere.Clear();
    }

    /// <summary>
    /// Loads the state when it was not loaded yet (a page that opens first).
    /// </summary>
    public void EnsureLoaded()
    {
        if (_view is null && Access is not null)
        {
            Load();
        }
    }

    /// <summary>
    /// The text of one setting.
    /// </summary>
    public string Get(string id) => Values.GetValueOrDefault(id, "");

    /// <summary>
    /// Changes the text of one setting. A locked setting is not edited.
    /// </summary>
    public void Set(string id, string text)
    {
        if (!IsLocked(id) && Get(id) != text)
        {
            Values[id] = text;
            ChangedElsewhere.Remove(id);
            Raise();
        }
    }

    /// <summary>
    /// The setting is forced by the command line or the environment.
    /// </summary>
    public bool IsLocked(string id) => _view?.Fields.FirstOrDefault(f => f.Field.Id == id)?.Locked == true;

    /// <summary>
    /// The edit differs from the saved value (a trimmed comparison, as the service does it; a locked setting is never changed).
    /// </summary>
    public bool IsDirty(string id) => !IsLocked(id) && Get(id).Trim() != _baseValues.GetValueOrDefault(id, "").Trim();

    /// <summary>
    /// The saved value of a setting (for "only changed" and the "was ..." hints).
    /// </summary>
    public string Baseline(string id) => _baseValues.GetValueOrDefault(id, "");

    /// <summary>
    /// The dongle entries differ from the saved list (in content or order).
    /// </summary>
    public bool EntriesDirty => !Entries.Select(e => e.ToEntry()).Select(Normal).SequenceEqual(_baseEntries.Select(Normal));

    /// <summary>
    /// Ids of saved entries that are gone from the list now (re-adding an entry with the same id cancels the removal).
    /// </summary>
    public IReadOnlyList<string> RemovedEntryIds => [.. _baseEntries.Select(e => e.Id).Where(id => Entries.All(e => e.Id != id))];

    /// <summary>
    /// A new password is typed, or the stored one is to be removed.
    /// </summary>
    public bool PasswordDirty => _typedPassword is not null || RemovePassword;

    /// <summary>
    /// Number of changes: every changed setting, plus one for the dongle list, plus one for the password.
    /// </summary>
    public int ChangeCount => SettingsCatalog.Fields.Count(f => IsDirty(f.Id)) + (EntriesDirty ? 1 : 0) + (PasswordDirty ? 1 : 0);

    /// <summary>
    /// Number of changes inside a node (a parent adds up its leaves).
    /// </summary>
    public int ChangeCountIn(SettingsNode node) => SettingsTree.LeavesBelow(node).Sum(leaf =>
        SettingsTree.FieldsOf(leaf).Count(f => IsDirty(f.Id)) + (leaf.Cards.Contains(SpecialCard.DongleList) && EntriesDirty ? 1 : 0)
        + (leaf.Cards.Contains(SpecialCard.MqttPassword) && PasswordDirty ? 1 : 0));

    /// <summary>
    /// A pending change only applies after a restart.
    /// </summary>
    public bool NeedsRestart => SettingsCatalog.Fields.Any(f => f.Apply == ApplyMode.Restart && IsDirty(f.Id))
        || (EntriesDirty && (Entries.Count != _baseEntries.Count || Entries.Any(e => _baseEntries.FirstOrDefault(b => b.Id == e.Id) is not { } b || b.Enabled != e.Enabled)));

    /// <summary>
    /// Adds a dongle entry.
    /// </summary>
    public void AddEntry(DongleEntry entry)
    {
        Entries.Add(new EntryEdit(entry, Raise));
        Raise();
    }

    /// <summary>
    /// Removes a dongle entry from the list (the file changes with Save).
    /// </summary>
    public void RemoveEntry(EntryEdit entry)
    {
        Entries.Remove(entry);
        Raise();
    }

    /// <summary>
    /// Marks the stored password for removal and forgets a typed one.
    /// </summary>
    public void MarkPasswordForRemoval()
    {
        _typedPassword = null;
        RemovePassword = true;
        Raise();
    }

    /// <summary>
    /// Forgets a typed password and a pending removal.
    /// </summary>
    public void ClearPassword()
    {
        _typedPassword = null;
        RemovePassword = false;
        Raise();
    }

    /// <summary>
    /// Drops every edit and takes the saved state again.
    /// </summary>
    public void Discard()
    {
        Load();
        Raise();
    }

    /// <summary>
    /// What a save would send: only the changed settings (so an untouched setting is never overwritten with an old value), the
    /// whole dongle list when it changed, and the password action.
    /// </summary>
    public SettingsChange BuildChange() => new(
        SettingsCatalog.Fields.Where(f => IsDirty(f.Id)).ToDictionary(f => f.Id, f => Get(f.Id)),
        AcknowledgedPlainHttp,
        EntriesDirty ? [.. Entries.Select(e => e.ToEntry())] : null,
        RemovePassword ? PasswordAction.Remove : PasswordAction.Set(_typedPassword));

    /// <summary>
    /// Sends everything to the service. On success the draft takes the saved state; on failure it stays as it is. A typed password is
    /// dropped either way.
    /// </summary>
    public async Task<SaveOutcome> SaveAsync()
    {
        if (Access is null)
        {
            return new SaveOutcome(false, "Settings are not available in this session.", []);
        }

        Saving = true;
        Raise();
        try
        {
            var outcome = await Access.SaveAllAsync(BuildChange());
            _typedPassword = null; // whatever happened, the text is not kept
            if (outcome.Ok)
            {
                Load();
            }

            return outcome;
        }
        finally
        {
            Saving = false;
            Raise();
        }
    }

    /// <summary>
    /// Compares the service's state with the baseline and takes over what changed outside: a setting the operator did not touch
    /// follows silently, one that is being edited keeps the edit and is listed in <see cref="ChangedElsewhere"/>.
    /// </summary>
    /// <returns>True when something visible changed.</returns>
    public bool Reconcile()
    {
        if (Access is null || _view is null)
        {
            return false;
        }

        var view = Access.View();
        var entries = Access.DongleEntries().Entries;
        var signature = Signature(view, entries);
        if (signature == _signature)
        {
            return false;
        }

        foreach (var f in view.Fields)
        {
            var old = _baseValues.GetValueOrDefault(f.Field.Id, "");
            if (old.Trim() == f.Value.Trim())
            {
                continue;
            }

            if (Get(f.Field.Id).Trim() == old.Trim())
            {
                Values[f.Field.Id] = f.Value; // not edited: follow the file
            }
            else if (Get(f.Field.Id).Trim() != f.Value.Trim())
            {
                ChangedElsewhere[f.Field.Id] = f.Value; // edited and different: keep the edit, say so
            }
        }

        if (!entries.Select(Normal).SequenceEqual(_baseEntries.Select(Normal)))
        {
            if (EntriesDirty)
            {
                EntriesChangedElsewhere = true;
            }
            else
            {
                Entries = [.. entries.Select(e => new EntryEdit(e, Raise))];
            }

            _baseEntries = [.. entries];
        }

        _view = view;
        _baseValues = view.Fields.ToDictionary(f => f.Field.Id, f => f.Value);
        _signature = signature;
        return true;
    }

    private string Signature() => _view is null ? "" : Signature(_view, _baseEntries);

    // One string that changes when anything the page shows from the service changes.
    private static string Signature(SettingsView view, IEnumerable<DongleEntry> entries) =>
        string.Join("\n", view.Fields.Select(f => $"{f.Field.Id}={f.Value}|{f.Source}|{f.Locked}|{f.RestartPending}"))
        + $"\n{view.ConfigPath}|{view.ConfigExists}|{view.FirstSaveNotice}\n" + string.Join("\n", entries.Select(Normal));

    // An entry as text, trimmed the way the service writes it (empty and null serial / port are the same).
    private static string Normal(DongleEntry e) => $"{e.Id}|{e.Label?.Trim()}|{Clean(e.Serial)}|{Clean(e.Port)}|{e.Enabled}";

    private static string Clean(string? text) => string.IsNullOrWhiteSpace(text) ? "" : text.Trim();

    private void Raise() => Changed?.Invoke();
}
