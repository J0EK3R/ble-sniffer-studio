// The config file writer never leaves an unreadable file, keeps a one-time copy of hand-written files, and the secret files
// are private from the first moment.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// Safety rules of <see cref="ConfigFileWriter"/> and <see cref="PrivateFiles"/>.
/// </summary>
public sealed class ConfigFileSafetyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-safe-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    private static JsonObject Patch(string key, JsonNode? value) => new() { ["mqtt"] = new JsonObject { [key] = value } };

    /// <summary>
    /// Control characters, DEL included, are escaped and the file reads back unchanged.
    /// </summary>
    [Theory]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0001b\u001Fc")]
    [InlineData("quote\" back\\ tab\t nl\n [mcp] host = \"x\"")]
    [InlineData("\u0085\u2028\u2029")]
    public void AwkwardTextSurvivesTheRoundTrip(string text)
    {
        var path = Path.Combine(_dir, "config.toml");
        ConfigFileWriter.SaveSections(path, Patch("prefix", text));
        Assert.Equal(text, (string?)SettingsLoader.ReadFile(path)["mqtt"]!["prefix"]);
    }

    /// <summary>
    /// A value that cannot be written (a lone surrogate) is refused and neither the file nor the backup is touched.
    /// </summary>
    [Fact]
    public void UnwritableValueLeavesFileAndBackupUntouched()
    {
        var path = Path.Combine(_dir, "config.toml");
        ConfigFileWriter.SaveSections(path, Patch("prefix", "first"));
        ConfigFileWriter.SaveSections(path, Patch("prefix", "second")); // .bak now holds "first"
        var file = File.ReadAllText(path);
        var backup = File.ReadAllText(path + ".bak");

        Assert.Throws<ConfigFileException>(() => ConfigFileWriter.SaveSections(path, Patch("prefix", "bad\uD800value")));

        Assert.Equal(file, File.ReadAllText(path));
        Assert.Equal(backup, File.ReadAllText(path + ".bak"));
        Assert.False(File.Exists(path + ".tmp"));
    }

    /// <summary>
    /// A hand-written file is copied once to .orig (comments survive there); later saves never overwrite it.
    /// </summary>
    [Fact]
    public void HandWrittenFileIsKeptOnceAsOrig()
    {
        var path = Path.Combine(_dir, "config.toml");
        const string original = "# my comment\n[mqtt]\nprefix = \"mine\" # inline\n";
        File.WriteAllText(path, original);
        Assert.True(ConfigFileWriter.NeedsOriginalCopy(path));

        ConfigFileWriter.SaveSections(path, Patch("prefix", "one"));
        Assert.Equal(original, File.ReadAllText(path + ".orig"));
        Assert.False(ConfigFileWriter.NeedsOriginalCopy(path));
        Assert.Equal(original, File.ReadAllText(path + ".bak")); // the previous version

        ConfigFileWriter.SaveSections(path, Patch("prefix", "two"));
        Assert.Equal(original, File.ReadAllText(path + ".orig")); // never overwritten
        Assert.Contains("one", File.ReadAllText(path + ".bak"));
    }

    /// <summary>
    /// A file the application wrote itself needs no .orig, and a new file needs none either.
    /// </summary>
    [Fact]
    public void OwnFilesGetNoOrig()
    {
        var path = Path.Combine(_dir, "config.toml");
        Assert.False(ConfigFileWriter.NeedsOriginalCopy(path));
        ConfigFileWriter.SaveSections(path, Patch("prefix", "one"));
        ConfigFileWriter.SaveSections(path, Patch("prefix", "two"));
        Assert.False(File.Exists(path + ".orig"));
    }

    /// <summary>
    /// Secret files are created with mode 0600 and a new folder with 0700; a folder that exists keeps its mode (Unix).
    /// </summary>
    [Fact]
    public void PrivateFilesAreCreatedPrivate()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var existing = Path.Combine(_dir, "existing");
        Directory.CreateDirectory(existing, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        PrivateFiles.CreateDirectory(existing);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute, File.GetUnixFileMode(existing));

        var fresh = Path.Combine(_dir, "fresh", "data");
        var store = new TokenStore(fresh);
        store.GetOrCreate();
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(fresh));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.Path));

        var secrets = new FileSecretStore(Path.Combine(_dir, "secrets"));
        secrets.Write("x", "value");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Directory.GetFiles(Path.Combine(_dir, "secrets")).Single()));
    }
}
