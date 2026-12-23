// Finds a program on the PATH, the way a shell would.

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// Looks a program name up in the directories of a PATH value. The file system is a parameter so the lookup is tested without real programs.
/// </summary>
/// <param name="IsExecutable">True when the full path is an executable file.</param>
public sealed class ExecutableFinder(Func<string, bool> IsExecutable)
{
    /// <summary>
    /// The real file system: a regular file with an execute bit.
    /// </summary>
    public static ExecutableFinder FileSystem { get; } = new(path =>
        !OperatingSystem.IsWindows() && File.Exists(path)
        && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    /// <summary>
    /// The first match of <paramref name="name"/> in <paramref name="pathVariable"/>, or null.
    /// </summary>
    /// <param name="name">A plain program name (no directory part).</param>
    /// <param name="pathVariable">The PATH value, directories separated by ':'.</param>
    public string? Find(string name, string? pathVariable)
    {
        if (string.IsNullOrEmpty(pathVariable) || name.Contains('/'))
        {
            return null;
        }

        return pathVariable.Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Where(dir => dir.StartsWith('/')) // a relative PATH entry would make the result depend on the current directory
            .Select(dir => dir.TrimEnd('/') + "/" + name) // Unix paths: '/' on every host
            .FirstOrDefault(IsExecutable);
    }
}
