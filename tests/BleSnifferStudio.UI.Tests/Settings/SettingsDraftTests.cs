// The draft of the Settings page: dirty tracking, counts, discard, reconcile with changes from outside, the save payload.

using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.SettingsPanel;
using Xunit;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

public sealed class SettingsDraftTests
{
    private static async Task<(SettingsDraft Draft, FakeSettingsAccess Fake)> CreateAsync(string locked = "")
    {
        var rig = await EngineRig.CreateAsync();
        var fake = new FakeSettingsAccess(locked);
        var draft = new SettingsDraft(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView(null, false, "", rig.Dir, null), null, null, Configuration: fake));
        draft.Load();
        return (draft, fake);
    }

    /// <summary>
    /// An edit is dirty, going back to the original makes it clean again, the count follows.
    /// </summary>
    [Fact]
    public async Task EditThenRevertIsClean()
    {
        var (draft, _) = await CreateAsync();
        Assert.Equal(0, draft.ChangeCount);
        draft.Set("mqtt.host", "broker");
        Assert.True(draft.IsDirty("mqtt.host"));
        Assert.Equal(1, draft.ChangeCount);
        draft.Set("mqtt.host", draft.Baseline("mqtt.host"));
        Assert.Equal(0, draft.ChangeCount);
        draft.Set("mqtt.prefix", draft.Baseline("mqtt.prefix") + "  "); // trailing blanks are no change
        Assert.Equal(0, draft.ChangeCount);
    }

    /// <summary>
    /// Counts per node add up the leaves; the password and the dongle list count in their leaf.
    /// </summary>
    [Fact]
    public async Task CountsPerNodeAddUp()
    {
        var (draft, _) = await CreateAsync();
        draft.Set("mqtt.host", "b");
        draft.Set("mqtt.ha_control", "true");
        draft.TypedPassword = "x";
        draft.AddEntry(new DongleEntry("d1", "", "S", null, true));
        Assert.Equal(4, draft.ChangeCount);
        Assert.Equal(3, draft.ChangeCountIn(SettingsTree.Find("mqtt")!));
        Assert.Equal(2, draft.ChangeCountIn(SettingsTree.Find("mqtt/broker")!));
        Assert.Equal(1, draft.ChangeCountIn(SettingsTree.Find("dongles")!));
        Assert.Equal(0, draft.ChangeCountIn(SettingsTree.Find("capture")!));
    }

    /// <summary>
    /// A locked setting cannot be edited.
    /// </summary>
    [Fact]
    public async Task LockedIsNeverChanged()
    {
        var (draft, _) = await CreateAsync("mcp.port");
        draft.Set("mcp.port", "1234");
        Assert.False(draft.IsDirty("mcp.port"));
        Assert.Equal(0, draft.ChangeCount);
    }

    /// <summary>
    /// Discard drops fields, entries and the typed password.
    /// </summary>
    [Fact]
    public async Task DiscardDropsEverything()
    {
        var (draft, _) = await CreateAsync();
        draft.Set("log.level", "ERROR");
        draft.AddEntry(new DongleEntry("d1", "", "S", null, true));
        draft.TypedPassword = "pw";
        draft.Discard();
        Assert.Equal(0, draft.ChangeCount);
        Assert.Empty(draft.Entries);
        Assert.Null(draft.TypedPassword);
    }

    /// <summary>
    /// Save sends only the changed settings, the entries when they changed, the password action; the draft is clean afterwards and
    /// the typed password is gone also after a refused save.
    /// </summary>
    [Fact]
    public async Task SaveSendsOnlyTheChanges()
    {
        var (draft, fake) = await CreateAsync();
        draft.Set("log.level", "ERROR");
        draft.TypedPassword = "pw";
        var outcome = await draft.SaveAsync();
        Assert.True(outcome.Ok);
        var sent = Assert.Single(fake.Saves);
        Assert.Equal(["log.level"], sent.Values.Keys);
        Assert.Null(sent.Entries);
        Assert.Equal(PasswordActionKind.Set, sent.Password.Kind);
        Assert.Equal(0, draft.ChangeCount);

        draft.Set("log.level", "DEBUG");
        draft.TypedPassword = "again";
        fake.Next = new SaveOutcome(false, "no", [], "log.level");
        Assert.False((await draft.SaveAsync()).Ok);
        Assert.Equal(2, draft.ChangeCount); // the edit and the typed password stay
        Assert.Equal("again", draft.TypedPassword);
    }

    /// <summary>
    /// A refused save keeps the typed password: the operator corrects the other value, saves again, and the password is stored.
    /// </summary>
    [Fact]
    public async Task RefusedSaveKeepsThePasswordForTheNextTry()
    {
        var (draft, fake) = await CreateAsync();
        draft.Set("mqtt.port", "abc");
        draft.TypedPassword = "secret-pw";
        fake.Next = new SaveOutcome(false, "port: expected a whole number", [], "mqtt.port");
        Assert.False((await draft.SaveAsync()).Ok);
        Assert.Equal("secret-pw", draft.TypedPassword);

        fake.Next = new SaveOutcome(true, "Saved.", []);
        draft.Set("mqtt.port", "1884");
        Assert.True((await draft.SaveAsync()).Ok);
        Assert.Equal(2, fake.Saves.Count);
        Assert.Equal(PasswordActionKind.Set, fake.Saves[1].Password.Kind);
        Assert.Equal("secret-pw", fake.Saves[1].Password.Text);
        Assert.Null(draft.TypedPassword); // stored: gone from the draft
        Assert.DoesNotContain("secret-pw", fake.Saves[1].Password.ToString()); // the action never prints the text
    }

    /// <summary>
    /// Removing d1 and adding a new entry (again d1) is no removal any more.
    /// </summary>
    [Fact]
    public async Task ReAddedEntryIsNotRemoved()
    {
        var (draft, fake) = await CreateAsync();
        fake.Entries.Add(new DongleEntry("d1", "", "S1", null, true));
        draft.Load();
        draft.RemoveEntry(draft.Entries[0]);
        Assert.Equal(["d1"], draft.RemovedEntryIds);
        draft.AddEntry(new DongleEntry("d1", "", "S1", null, true));
        Assert.Empty(draft.RemovedEntryIds);
        Assert.False(draft.EntriesDirty);
    }

    /// <summary>
    /// Restart is needed for a restart setting and for added / removed / enabled-changed entries, not for a label edit.
    /// </summary>
    [Fact]
    public async Task NeedsRestartFollowsTheApplyMode()
    {
        var (draft, fake) = await CreateAsync();
        draft.Set("mqtt.host", "x");
        Assert.False(draft.NeedsRestart);
        draft.Set("log.level", "ERROR");
        Assert.True(draft.NeedsRestart);
        draft.Discard();
        fake.Entries.Add(new DongleEntry("d1", "", "S1", null, true));
        draft.Load();
        draft.Entries[0].Label = "left";
        Assert.False(draft.NeedsRestart);
        draft.Entries[0].Enabled = false;
        Assert.True(draft.NeedsRestart);
    }

    /// <summary>
    /// Reconcile: an untouched setting follows the file, an edited one keeps the edit and is reported, nothing changed = false.
    /// </summary>
    [Fact]
    public async Task ReconcileKeepsEditsAndFollowsTheRest()
    {
        var (draft, fake) = await CreateAsync();
        Assert.False(draft.Reconcile());
        draft.Set("mqtt.host", "mine");
        fake.ChangeInFile("mqtt.host", "theirs");
        fake.ChangeInFile("mqtt.prefix", "pfx");
        Assert.True(draft.Reconcile());
        Assert.Equal("mine", draft.Get("mqtt.host"));
        Assert.Equal("theirs", draft.ChangedElsewhere["mqtt.host"]);
        Assert.Equal("pfx", draft.Get("mqtt.prefix"));
        Assert.False(draft.IsDirty("mqtt.prefix"));
        draft.Set("mqtt.host", "theirs"); // the same as the file now: clean
        Assert.False(draft.IsDirty("mqtt.host"));
    }

    /// <summary>
    /// Entries changed in the file: a clean list follows, an edited one is flagged.
    /// </summary>
    [Fact]
    public async Task ReconcileEntries()
    {
        var (draft, fake) = await CreateAsync();
        fake.Entries.Add(new DongleEntry("d1", "", "S1", null, true));
        Assert.True(draft.Reconcile());
        Assert.Single(draft.Entries);
        Assert.False(draft.EntriesDirty);
        draft.Entries[0].Label = "edited";
        fake.Entries.Add(new DongleEntry("d2", "", null, "COM3", true));
        draft.Reconcile();
        Assert.True(draft.EntriesChangedElsewhere);
        Assert.Equal("edited", draft.Entries[0].Label);
    }

    /// <summary>
    /// The password action never prints the text.
    /// </summary>
    [Fact]
    public void PasswordActionHidesTheText() => Assert.DoesNotContain("hunter2", PasswordAction.Set("hunter2").ToString());
}
