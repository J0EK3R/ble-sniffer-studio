// Resolution of the file names found in the settings: relative names are relative to the folder of the config file.

namespace BleSnifferStudio.Config;

/// <summary>
/// The one place that turns a path of the settings into the path the application uses, so that the loader and the
/// "show in Explorer" button of the Settings page agree.
/// </summary>
public static class SettingsPaths
{
    /// <summary>
    /// A rooted path stays as it is; a relative one is taken relative to <paramref name="configDir"/>. The result is not
    /// normalised (no <c>..</c> removal) and not checked for existence.
    /// </summary>
    /// <param name="raw">The path as written in the file or typed on the page.</param>
    /// <param name="configDir">Folder of the config file (the data directory when there is none).</param>
    public static string Resolve(string raw, string configDir) => Path.IsPathRooted(raw) ? raw : Path.Combine(configDir, raw);
}
