// The settings service behind the Settings page: sources, validation, saving, applying and what it never writes.

using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class SettingsServiceTests
{
    private static string TempDir() => Directory.CreateTempSubdirectory("bss-set-").FullName;

    // A rig with a data directory (so the config file goes there) and the given token source.
    private static Task<HostRig> RigAsync(string dir, Action<Settings>? more = null) => HostRig.StartAsync(web: true, tweak: s =>
    {
        s.DataDir = dir;
        s.TokenSource = TokenSource.Stored;
        more?.Invoke(s);
    });

    private static ISettingsAccess Service(HostRig rig) => rig.App.Container.Resolve<ISettingsAccess>();

    private static FieldView Field(ISettingsAccess service, string id) => service.View().Fields.Single(f => f.Field.Id == id);

    private static Dictionary<string, string> Values(params (string Id, string Value)[] pairs) => pairs.ToDictionary(p => p.Id, p => p.Value);

    /// <summary>
    /// Values the test rig overrides (like a command line would) are locked and say so; the others show file or default.
    /// </summary>
    [Fact]
    public async Task ViewMarksOverriddenAndDefaultValues()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        var port = Field(service, "mcp.port"); // the rig binds port 0, the file says nothing
        Assert.True(port.Locked);
        Assert.Equal("command line or environment", port.Source);
        var buffer = Field(service, "sniffer.buffer_frames");
        Assert.False(buffer.Locked);
        Assert.Equal(("default", "20000"), (buffer.Source, buffer.Value));
        var view = service.View();
        Assert.Equal(Path.Combine(dir, "config.toml"), view.ConfigPath);
        Assert.False(view.ConfigExists);
        Assert.Contains("created here", view.ConfigReason);
        Assert.Equal(Path.Combine(dir, TokenStore.FileName), view.TokenFile);
    }

    /// <summary>
    /// Saving creates the file (and folder) when none exists, writes only changed values, validates like the loader, and
    /// marks restart settings as pending; a second save keeps the backup.
    /// </summary>
    [Fact]
    public async Task SaveCreatesTheFileAndMarksRestartSettings()
    {
        var dir = Path.Combine(TempDir(), "profile"); // the data directory does not exist yet
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        var outcome = await service.SaveAsync(Values(("sniffer.buffer_frames", "5000"), ("log.level", "debug"), ("sniffer.autostart", "true")), false);
        Assert.True(outcome.Ok, outcome.Message);
        Assert.Contains("sniffer.buffer_frames", outcome.Restart);
        Assert.Contains("log.level", outcome.Restart);
        var file = SettingsLoader.ReadFile(Path.Combine(dir, "config.toml"));
        Assert.Equal(5000L, (long)file["sniffer"]!["buffer_frames"]!);
        Assert.Equal("DEBUG", file["log"]!["level"]!.GetValue<string>());
        Assert.Null(file["sniffer"]!["autostart"]); // unchanged from the default: not written
        var buffer = Field(service, "sniffer.buffer_frames");
        Assert.Equal(("5000", true, "file"), (buffer.Value, buffer.RestartPending, buffer.Source));
        Assert.False(buffer.Locked); // pending, not overridden
        var second = await service.SaveAsync(Values(("sniffer.buffer_frames", "6000")), false);
        Assert.Contains(".bak", second.Message);
        Assert.True(File.Exists(Path.Combine(dir, "config.toml.bak")));
    }

    /// <summary>
    /// Invalid values are refused with the loader's message and nothing is written; locked settings are ignored.
    /// </summary>
    [Fact]
    public async Task InvalidAndLockedValuesWriteNothing()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var service = Service(rig);
        var tooSmall = await service.SaveAsync(Values(("sniffer.buffer_frames", "5")), false);
        Assert.False(tooSmall.Ok);
        Assert.Contains("buffer_frames must be 100..1000000", tooSmall.Message);
        var notNumber = await service.SaveAsync(Values(("sniffer.buffer_frames", "many")), false);
        Assert.Contains("expected a whole number", notNumber.Message);
        var badLevel = await service.SaveAsync(Values(("log.level", "LOUD")), false);
        Assert.False(badLevel.Ok);
        var locked = await service.SaveAsync(Values(("mcp.port", "9999")), false); // overridden by the rig: ignored
        Assert.Equal("Nothing changed.", locked.Message);
        Assert.False(File.Exists(Path.Combine(dir, "config.toml")));
    }

    /// <summary>
    /// LAN access needs the confirmation of plain HTTP and a token; with both it is saved and needs a restart.
    /// </summary>
    [Fact]
    public async Task LanAccessNeedsConfirmationAndAToken()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir, s => s.Mcp.Host = "127.0.0.1");
        var service = Service(rig);
        var plain = await service.SaveAsync(Values(("mcp.host", "0.0.0.0")), false);
        Assert.False(plain.Ok);
        Assert.Contains("plain HTTP", plain.Message);
        var ok = await service.SaveAsync(Values(("mcp.host", "0.0.0.0")), true);
        Assert.True(ok.Ok, ok.Message);
        Assert.Contains("mcp.host", ok.Restart);
        await using var open = await HostRig.StartAsync(noAuth: true, tweak: s => { s.DataDir = TempDir(); s.McpToken = null; });
        var refused = await Service(open).SaveAsync(Values(("mcp.host", "0.0.0.0")), true);
        Assert.False(refused.Ok);
        Assert.Contains("needs an access token", refused.Message);
    }

    /// <summary>
    /// A new serial port takes effect at once: the engine closes the dongle and opens it again with the new selection.
    /// </summary>
    [Fact]
    public async Task SerialPortChangeReconnectsAtOnce()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        var opens = rig.Dongle.Opens;
        var outcome = await Service(rig).SaveAsync(Values(("sniffer.port", "SIM0")), false);
        Assert.True(outcome.Ok, outcome.Message);
        Assert.Empty(outcome.Restart);
        Assert.Contains("Applied at once", outcome.Message);
        Assert.True(await TestSupport.Polling.UntilAsync(() => rig.Dongle.Opens > opens && rig.App.Engine.Settled));
        Assert.Equal("SIM0", Field(Service(rig), "sniffer.port").Value);
    }

    /// <summary>
    /// Neither token nor password reach the config file: it only has settings, and a saved file has no secret keys.
    /// </summary>
    [Fact]
    public async Task ConfigFileNeverContainsSecrets()
    {
        var dir = TempDir();
        await using var rig = await RigAsync(dir);
        await Service(rig).SaveAsync(Values(("mqtt.host", "broker"), ("mqtt.username", "bob"), ("sniffer.buffer_frames", "7000")), false);
        var text = File.ReadAllText(Path.Combine(dir, "config.toml"));
        Assert.DoesNotContain(HostRig.Token, text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
    }
}
