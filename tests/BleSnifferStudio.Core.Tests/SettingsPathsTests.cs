// SettingsPaths.Resolve pins how the application resolves the paths of the settings (and so what the Explorer button opens).

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

public sealed class SettingsPathsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-paths-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>
    /// A relative path is taken relative to the config directory, a rooted one stays.
    /// </summary>
    [Fact]
    public void RelativeIsCombinedRootedStays()
    {
        var abs = Path.Combine(_dir, "abs");
        Assert.Equal(Path.Combine(_dir, "rec"), SettingsPaths.Resolve("rec", _dir));
        Assert.Equal(Path.Combine(_dir, "a", "b.txt"), SettingsPaths.Resolve(Path.Combine("a", "b.txt"), _dir));
        Assert.Equal(abs, SettingsPaths.Resolve(abs, "/elsewhere"));
    }

    /// <summary>
    /// The loader resolves record_dir and log file the same way (relative to the config file).
    /// </summary>
    [Fact]
    public void LoaderUsesTheSameRule()
    {
        var file = Path.Combine(_dir, "config.toml");
        File.WriteAllText(file, "[sniffer]\nrecord_dir = \"rec\"\n[log]\nfile = \"logs/x.log\"\n");
        var settings = SettingsLoader.Load(file, new Dictionary<string, string> { ["BLE_SNIFFER_MCP_TOKEN"] = "t" });
        Assert.Equal(Path.GetFullPath(SettingsPaths.Resolve("rec", _dir)), settings.Sniffer.RecordDir);
        Assert.Equal(Path.GetFullPath(SettingsPaths.Resolve("logs/x.log", _dir)), settings.Log.File);
    }
}
