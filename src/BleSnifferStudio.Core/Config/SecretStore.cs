// Storage for secrets the application keeps for the user (the MQTT password). Never the config file.

namespace BleSnifferStudio.Config;

/// <summary>
/// Reads and writes named secrets. The Windows app and the CLI on Windows use DPAPI (see the Host); other systems use
/// <see cref="FileSecretStore"/>.
/// </summary>
public interface ISecretStore
{
    /// <summary>
    /// The secret, or null when there is none.
    /// </summary>
    string? Read(string name);

    /// <summary>
    /// Stores the secret (replacing an older one).
    /// </summary>
    void Write(string name, string value);

    /// <summary>
    /// Removes the secret; nothing happens when there is none.
    /// </summary>
    void Delete(string name);
}

/// <summary>
/// Secrets as files with user-only permissions in the data directory. Weaker than an operating system key store: whoever
/// can read the user's files can read the secret. Used where no such store exists (Linux, macOS).
/// </summary>
/// <param name="directory">Directory of the secret files (created on the first write).</param>
public sealed class FileSecretStore(string directory) : ISecretStore
{
    /// <inheritdoc />
    public string? Read(string name) => File.Exists(PathOf(name)) ? File.ReadAllText(PathOf(name)) : null;

    /// <inheritdoc />
    public void Write(string name, string value)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var temp = PathOf(name) + ".tmp";
        File.WriteAllText(temp, value);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temp, PathOf(name), true);
    }

    /// <inheritdoc />
    public void Delete(string name) => File.Delete(PathOf(name));

    // The name becomes a file name: only letters, digits and dashes, so it can never leave the directory.
    private string PathOf(string name) => Path.Combine(directory, new string(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray()) + ".secret");
}
