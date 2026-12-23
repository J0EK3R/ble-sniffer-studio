// Tests of the stored access token and the data directory resolution.

using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Core.Tests;

/// <summary>
/// <see cref="TokenStore"/> and <see cref="StudioPaths"/> on temporary directories.
/// </summary>
public sealed class TokenStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bss-token-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>
    /// The token is created once, reused by every later call and by a second store object (CLI and Windows app).
    /// </summary>
    [Fact]
    public void IsCreatedOnceAndReused()
    {
        var store = new TokenStore(Path.Combine(_dir, "a", "b")); // the directory does not exist yet
        Assert.Null(store.Read());
        var token = store.GetOrCreate();
        Assert.Matches("^[0-9a-f]{64}$", token);
        Assert.Equal(token, store.GetOrCreate());
        Assert.Equal(token, new TokenStore(Path.Combine(_dir, "a", "b")).GetOrCreate());
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "a", "b"), "*.tmp")); // the atomic write leaves no temp file
    }

    /// <summary>
    /// Regenerate replaces the token; an existing file of the Windows app is read unchanged.
    /// </summary>
    [Fact]
    public void RegenerateReplacesAndExistingFilesAreRead()
    {
        File.WriteAllText(Path.Combine(_dir, TokenStore.FileName), "old-token-of-the-windows-app\n");
        var store = new TokenStore(_dir);
        Assert.Equal("old-token-of-the-windows-app", store.GetOrCreate());
        var fresh = store.Regenerate();
        Assert.NotEqual("old-token-of-the-windows-app", fresh);
        Assert.Equal(fresh, store.Read());
    }

    /// <summary>
    /// The file is readable by its owner only (Unix).
    /// </summary>
    [Fact]
    public void FileIsPrivateOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new TokenStore(_dir);
        store.GetOrCreate();
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.Path));
    }

    /// <summary>
    /// The data directory follows APPDATA, then XDG_CONFIG_HOME, then ~/.config; never the working directory.
    /// </summary>
    [Fact]
    public void DataDirResolution()
    {
        Assert.Equal(Path.Combine(_dir, "ble-sniffer-studio"), StudioPaths.DataDir(new Dictionary<string, string> { ["APPDATA"] = _dir, ["XDG_CONFIG_HOME"] = "/x" }));
        Assert.Equal(Path.Combine(_dir, "ble-sniffer-studio"), StudioPaths.DataDir(new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = _dir }));
        Assert.Equal(Path.Combine(_dir, ".config", "ble-sniffer-studio", "config.toml"), StudioPaths.ConfigFile(new Dictionary<string, string> { ["HOME"] = _dir }));
    }
}
