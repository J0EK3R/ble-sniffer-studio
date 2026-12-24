// One running desktop app per user: an exclusive lock on a file in the data directory.

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// Holds the lock file <c>app.lock</c> for the lifetime of the app. On Unix .NET maps FileShare.None to an advisory lock (flock), which the system releases
/// when the process ends, even after a crash, so there is no stale lock to clean up.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly FileStream _file;

    private SingleInstance(FileStream file) => _file = file;

    /// <summary>
    /// Takes the lock; null when another instance holds it.
    /// </summary>
    /// <param name="dataDir">The data directory (created when missing).</param>
    public static SingleInstance? TryAcquire(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        try
        {
            return new SingleInstance(new FileStream(Path.Combine(dataDir, "app.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException)
        {
            return null; // sharing violation: the other instance has it
        }
    }

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();
}
