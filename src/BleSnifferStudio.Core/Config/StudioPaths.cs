// Where the application keeps its own files: independent of the working directory.
//
// One directory per user ("data directory") holds the stored token, the config file written by the UI, the
// protected secrets and the web session keys. CLI and Windows app resolve the same directory, so both can be used
// alternately on one PC with the same settings.

namespace BleSnifferStudio.Config;

/// <summary>
/// Resolution of the per-user data directory and the files in it.
/// </summary>
public static class StudioPaths
{
    /// <summary>
    /// Name of the data directory below the user's configuration directory.
    /// </summary>
    public const string DirectoryName = "ble-sniffer-studio";

    /// <summary>
    /// Name of the config file the UI creates in the data directory.
    /// </summary>
    public const string ConfigFileName = "config.toml";

    /// <summary>
    /// The data directory: <c>%APPDATA%\ble-sniffer-studio</c> on Windows, else <c>$XDG_CONFIG_HOME</c> or
    /// <c>~/.config</c> plus <c>ble-sniffer-studio</c>. Not created here.
    /// </summary>
    /// <param name="env">Environment variables (injected for tests).</param>
    public static string DataDir(IReadOnlyDictionary<string, string> env)
    {
        string Get(string name) => env.TryGetValue(name, out var v) ? v : "";
        var baseDir = Get("APPDATA");
        if (baseDir.Length == 0)
        {
            baseDir = Get("XDG_CONFIG_HOME");
        }

        if (baseDir.Length == 0)
        {
            var home = Get("HOME").Length > 0 ? Get("HOME") : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            baseDir = Path.Combine(home, ".config");
        }

        return Path.GetFullPath(Path.Combine(baseDir, DirectoryName));
    }

    /// <summary>
    /// The config file the UI writes when no file is in use yet.
    /// </summary>
    public static string ConfigFile(IReadOnlyDictionary<string, string> env) => Path.Combine(DataDir(env), ConfigFileName);
}
