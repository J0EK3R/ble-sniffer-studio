// The access token the application creates once and stores (a plain file in the data directory).
//
// The file is the same one the Windows app already wrote (mcp-token.txt), so an existing token keeps working. It is
// plain text on purpose: it can be used as [mcp] token_file by scripts. Protection = user-only file permissions.

using System.Security.Cryptography;

namespace BleSnifferStudio.Config;

/// <summary>
/// Reads, creates and replaces the stored token.
/// </summary>
/// <param name="directory">The data directory.</param>
public sealed class TokenStore(string directory)
{
    /// <summary>
    /// Name of the token file.
    /// </summary>
    public const string FileName = "mcp-token.txt";

    private readonly object _lock = new();

    /// <summary>
    /// Full path of the token file.
    /// </summary>
    public string Path => System.IO.Path.Combine(directory, FileName);

    /// <summary>
    /// The stored token, or null when there is none yet.
    /// </summary>
    public string? Read()
    {
        lock (_lock)
        {
            return File.Exists(Path) && File.ReadAllText(Path).Trim() is { Length: > 0 } token ? token : null;
        }
    }

    /// <summary>
    /// The stored token; creates it on first use.
    /// </summary>
    public string GetOrCreate()
    {
        lock (_lock)
        {
            return Read() ?? Write(NewToken());
        }
    }

    /// <summary>
    /// Replaces the stored token by a new random one.
    /// </summary>
    public string Regenerate()
    {
        lock (_lock)
        {
            return Write(NewToken());
        }
    }

    /// <summary>
    /// Stores <paramref name="token"/> as it is (taking over a token that came from the environment or a token file).
    /// </summary>
    public void Set(string token)
    {
        lock (_lock)
        {
            Write(token.Trim());
        }
    }

    // 256 bit random, hex.
    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    // Atomic write (temp file + move) with user-only permissions where the platform supports them.
    private string Write(string token)
    {
        PrivateFiles.CreateDirectory(directory);
        var temp = Path + ".tmp";
        PrivateFiles.WriteAllText(temp, token + "\n"); // the token is a secret: mode 0600 from the start
        File.Move(temp, Path, true);
        return token;
    }
}
