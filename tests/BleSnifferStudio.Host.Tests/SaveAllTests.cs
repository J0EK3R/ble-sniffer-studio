// One save for everything: settings, dongle entries and the MQTT password are validated together and written once.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public sealed class SaveAllTests
{
    private static string TempDir() => Directory.CreateTempSubdirectory("bss-all-").FullName;

    private static Task<HostRig> RigAsync(string dir, Action<Settings>? more = null) => HostRig.StartAsync(web: true, tweak: s =>
    {
        s.DataDir = dir;
        s.TokenSource = TokenSource.Stored;
        more?.Invoke(s);
    });

    private static ISettingsAccess Service(HostRig rig) => rig.App.Container.Resolve<ISettingsAccess>();

    private static SettingsChange Change(Dictionary<string, string>? values = null, IReadOnlyList<DongleEntry>? entries = null, PasswordAction? password = null) =>
        new(values ?? [], false, entries, password ?? PasswordAction.None);

    /// <summary>
    /// A field, two dongle entries and a password go into one file write (one backup of the previous file), the restart list names both.
    /// </summary>
    [Fact]
    public async Task FieldsEntriesAndPasswordAreSavedTogether()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        var path = Path.Combine(dir, "config.toml");
        var first = await service.SaveAllAsync(Change(new() { ["log.level"] = "debug" }, [new("d1", "", "S1", null, true), new("d2", "", null, "COM7", true)], PasswordAction.Set("pw-one")));
        Assert.True(first.Ok, first.Message);
        Assert.Contains("log.level", first.Restart);
        Assert.Contains("sniffer.dongle", first.Restart);
        Assert.True(service.MqttPassword().Stored);
        Assert.Equal("DEBUG", (string)SettingsLoader.ReadFile(path)["log"]!["level"]!);
        Assert.DoesNotContain("pw-one", File.ReadAllText(path));
        Assert.DoesNotContain("pw-one", first.Message);

        var second = await service.SaveAllAsync(Change(new() { ["log.level"] = "info" }, password: PasswordAction.Remove));
        Assert.True(second.Ok, second.Message);
        Assert.Contains(".bak", second.Message);
        Assert.Single(Directory.GetFiles(dir, "config.toml.bak*"));
        Assert.False(service.MqttPassword().Stored);
    }

    /// <summary>
    /// An invalid field writes nothing: the file is byte-identical, the password is unchanged, and the id names the field.
    /// </summary>
    [Fact]
    public async Task InvalidFieldWritesNothingAndNamesTheField()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        await service.SaveAllAsync(Change(new() { ["log.level"] = "debug" }, password: PasswordAction.Set("keep-me")));
        var path = Path.Combine(dir, "config.toml");
        var before = File.ReadAllBytes(path);

        var bad = await service.SaveAllAsync(Change(new() { ["sniffer.buffer_frames"] = "abc", ["log.level"] = "error" }, password: PasswordAction.Set("other")));
        Assert.False(bad.Ok);
        Assert.Equal("sniffer.buffer_frames", bad.InvalidId);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(service.MqttPassword().Stored);

        var tooSmall = await service.SaveAllAsync(Change(new() { ["sniffer.buffer_frames"] = "5" }));
        Assert.Equal("sniffer.buffer_frames", tooSmall.InvalidId); // loader error mapped to the key
    }

    /// <summary>
    /// An invalid dongle entry writes nothing either (not even the other settings) and is named as dongle:id.
    /// </summary>
    [Fact]
    public async Task InvalidEntryWritesNothing()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        var bad = await service.SaveAllAsync(Change(new() { ["log.level"] = "debug" }, [new("d1", "", "S1", null, true), new("d1", "", "S2", null, true)], PasswordAction.Set("zzz")));
        Assert.False(bad.Ok);
        Assert.StartsWith("dongle:", bad.InvalidId);
        Assert.False(File.Exists(Path.Combine(dir, "config.toml")));
        Assert.False(service.MqttPassword().Stored);
    }

    /// <summary>
    /// A password forced by the environment refuses the whole save before anything is written.
    /// </summary>
    [Fact]
    public async Task ForcedPasswordRefusesTheSave()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir, s =>
        {
            s.Mqtt.Password = "from-env";
            s.MqttPasswordFromEnvironment = true;
        });
        var service = Service(rig);
        var refused = await service.SaveAllAsync(Change(new() { ["log.level"] = "debug" }, password: PasswordAction.Set("x")));
        Assert.False(refused.Ok);
        Assert.Equal("mqtt.password", refused.InvalidId);
        Assert.DoesNotContain("from-env", refused.Message);
        Assert.False(File.Exists(Path.Combine(dir, "config.toml")));
    }

    /// <summary>
    /// When the file cannot be written the password that was set just before is put back.
    /// </summary>
    [Fact]
    public async Task WriteFailureRestoresThePassword()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        await service.SaveAllAsync(Change(password: PasswordAction.Set("old-pw")));
        Directory.CreateDirectory(Path.Combine(dir, "config.toml")); // a folder where the file should be: the write fails
        var failed = await service.SaveAllAsync(Change(new() { ["log.level"] = "debug" }, password: PasswordAction.Set("new-pw")));
        Assert.False(failed.Ok);
        Assert.Contains("previous password was kept", failed.Message);
        Assert.Equal("old-pw", rig.App.Container.Resolve<MqttHost>().Password());
    }

    /// <summary>
    /// Locked fields are ignored; nothing changed says so; the password text never shows up in the object's text form.
    /// </summary>
    [Fact]
    public async Task LockedAndUnchangedAndSecretHandling()
    {
        await using var rig = await RigAsync(TempDir());
        var service = Service(rig);
        var none = await service.SaveAllAsync(Change(new() { ["mcp.port"] = "9" }));
        Assert.True(none.Ok);
        Assert.Equal("Nothing changed.", none.Message);
        Assert.DoesNotContain("topsecret", Change(password: PasswordAction.Set("topsecret")).ToString());
    }
}
