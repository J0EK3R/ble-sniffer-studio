// Creates files and folders that only the current user may use, with the right permissions from the first moment.

namespace BleSnifferStudio.Config;

/// <summary>
/// Helpers for secret files (token, MQTT password) and their folders. On Unix the mode is given when the file or folder is
/// created, so there is no moment in which a secret is readable by others. Windows relies on the profile folder's access rules.
/// </summary>
public static class PrivateFiles
{
    /// <summary>
    /// Creates <paramref name="directory"/> (and missing parents) with mode 0700 on Unix. A folder that already exists keeps its mode.
    /// </summary>
    public static void CreateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> to a new file that is created with mode 0600 on Unix (an old file of that name is replaced).
    /// </summary>
    public static void WriteAllText(string path, string text)
    {
        File.Delete(path); // the creation mode only applies to a new file
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var writer = new StreamWriter(path, options);
        writer.Write(text);
    }
}
