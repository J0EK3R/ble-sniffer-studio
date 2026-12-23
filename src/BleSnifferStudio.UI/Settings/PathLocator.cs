// Finds what to show in the file manager for a path: the file, the folder, or the nearest existing parent. Pure logic (the file
// system is a parameter), so it is tested on every platform; the Windows app only starts Explorer with the result.

namespace BleSnifferStudio.UI.SettingsPanel;

/// <summary>
/// What exists at a path.
/// </summary>
public enum PathKind
{
    /// <summary>Nothing.</summary>
    Missing,

    /// <summary>A file.</summary>
    File,

    /// <summary>A directory.</summary>
    Directory,
}

/// <summary>
/// What to open.
/// </summary>
/// <param name="Kind">File: select it in its folder. Directory: open it. Missing: nothing can be opened (see <paramref name="Message"/>).</param>
/// <param name="Path">The absolute path to select or open (empty when nothing can be opened).</param>
/// <param name="Message">Why nothing can be opened (empty otherwise).</param>
public sealed record PathTarget(PathKind Kind, string Path, string Message)
{
    /// <summary>
    /// Something can be opened.
    /// </summary>
    public bool Ok => Kind != PathKind.Missing;
}

/// <summary>
/// The rules for "show this path in the file manager".
/// </summary>
public static class PathLocator
{
    /// <summary>
    /// Longest wait for the file system (an unreachable network share can take very long to answer).
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Works out what to open for <paramref name="raw"/>. Text that is not a plain file path is refused: an empty path, a NUL character,
    /// a double quote (the Explorer command line is built from the path, and a quote cannot be part of a Windows path anyway),
    /// a URL (<c>://</c>) and the raw device namespace (<c>\\?\GLOBALROOT</c>). The file system is asked on a worker, so a share that
    /// does not answer neither blocks the caller nor lasts longer than <paramref name="timeout"/>.
    /// </summary>
    /// <param name="raw">The path (absolute, or relative to the current directory).</param>
    /// <param name="probe">Tells what exists at a full path.</param>
    /// <param name="timeout">Longest wait for the whole walk up the parents.</param>
    public static async Task<PathTarget> LocateAsync(string? raw, Func<string, PathKind> probe, TimeSpan timeout)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0') || raw.Contains('"') || raw.Contains("://", StringComparison.Ordinal)
            || raw.Contains("GLOBALROOT", StringComparison.OrdinalIgnoreCase))
        {
            return Refused("This is not a file path.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Refused("This is not a valid file path.");
        }

        var walk = Task.Run(() => NearestExisting(full, probe));
        return await Task.WhenAny(walk, Task.Delay(timeout)) == walk ? await walk : Refused("The network path is not reachable.");
    }

    /// <summary>
    /// The command line argument string for <c>explorer.exe</c>: a file is selected (<c>/select,"path"</c>, Explorer's documented form), a
    /// folder is opened (<c>"path"</c>). The target comes from <see cref="LocateAsync"/>, which refuses a path with a double quote, so the
    /// quotes added here cannot be closed early.
    /// </summary>
    /// <param name="target">What to open; must be <see cref="PathTarget.Ok"/>.</param>
    public static string ExplorerArguments(PathTarget target) =>
        target.Kind == PathKind.File ? $"/select,\"{target.Path}\"" : $"\"{target.Path}\"";

    // The path itself when it exists, else its nearest existing parent; nothing when even the root is gone (a vanished drive).
    private static PathTarget NearestExisting(string full, Func<string, PathKind> probe)
    {
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            var kind = probe(current);
            if (kind != PathKind.Missing)
            {
                return new PathTarget(kind, current, "");
            }
        }

        return Refused("The path is not reachable (the drive may be gone).");
    }

    private static PathTarget Refused(string message) => new(PathKind.Missing, "", message);

    /// <summary>
    /// The real file system, to be passed as the probe of <see cref="LocateAsync"/>.
    /// </summary>
    public static PathKind ProbeFileSystem(string path) => File.Exists(path) ? PathKind.File : Directory.Exists(path) ? PathKind.Directory : PathKind.Missing;

    /// <summary>
    /// The folder a dialog should start in: the path itself when it is a folder, else the nearest existing folder above it; null when none.
    /// </summary>
    public static async Task<string?> StartFolderAsync(string? raw, Func<string, PathKind> probe)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0'))
        {
            return null;
        }

        var target = await LocateAsync(raw, probe, DefaultTimeout);
        return !target.Ok ? null : target.Kind == PathKind.Directory ? target.Path : Path.GetDirectoryName(target.Path);
    }
}
