// Secrets protected by the Windows Data Protection API (current user).

using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using BleSnifferStudio.Config;

namespace BleSnifferStudio.Host;

/// <summary>
/// Stores each secret as a DPAPI blob (<c>*.dpapi</c>) that only the same Windows user can decrypt.
/// </summary>
/// <param name="directory">Directory of the blobs (created on the first write).</param>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore(string directory) : ISecretStore
{
    private static readonly byte[] Entropy = "ble-sniffer-studio secret v1"u8.ToArray();

    /// <inheritdoc />
    public string? Read(string name)
    {
        var path = PathOf(name);
        return File.Exists(path)
            ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser))
            : null;
    }

    /// <inheritdoc />
    public void Write(string name, string value)
    {
        PrivateFiles.CreateDirectory(directory);
        var temp = PathOf(name) + ".tmp";
        File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
        File.Move(temp, PathOf(name), true);
    }

    /// <inheritdoc />
    public void Delete(string name) => File.Delete(PathOf(name));

    private string PathOf(string name) => Path.Combine(directory, new string(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray()) + ".dpapi");
}
