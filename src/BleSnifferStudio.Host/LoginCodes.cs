// One-time login codes: a short-lived secret that lets one browser in without typing the long-lived token.

using System.Security.Cryptography;
using System.Text;

namespace BleSnifferStudio.Host;

/// <summary>
/// In-memory store of login codes (128 bit, base64url). A code is valid once and for a limited time; at most
/// <see cref="MaxOutstanding"/> codes exist at the same time, so the store cannot be flooded.
/// </summary>
public sealed class LoginCodes(TimeProvider? time = null)
{
    /// <summary>
    /// Most codes that can wait to be used.
    /// </summary>
    public const int MaxOutstanding = 20;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, DateTimeOffset> _codes = [];
    private readonly object _lock = new();

    /// <summary>
    /// Creates a code that is valid for <paramref name="ttl"/>; the oldest one is dropped when the store is full.
    /// </summary>
    public string Create(TimeSpan ttl)
    {
        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        lock (_lock)
        {
            Purge();
            while (_codes.Count >= MaxOutstanding)
            {
                _codes.Remove(_codes.MinBy(c => c.Value).Key);
            }

            _codes[Hash(code)] = _time.GetUtcNow() + ttl;
        }

        return code;
    }

    /// <summary>
    /// True once for a valid code: the code is consumed (a second use fails).
    /// </summary>
    public bool TryConsume(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        lock (_lock)
        {
            Purge();
            return _codes.Remove(Hash(code)); // only the hash is stored; the lookup is by an unpredictable key
        }
    }

    // Drops expired codes.
    private void Purge()
    {
        var now = _time.GetUtcNow();
        foreach (var key in _codes.Where(c => c.Value <= now).Select(c => c.Key).ToList())
        {
            _codes.Remove(key);
        }
    }

    // Codes are kept hashed, so a memory dump of the store does not reveal an unused code.
    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}
