// Authentication of the web UI: the MCP token is exchanged for a signed session cookie.
//
// The cookie is stateless (expiry + HMAC keyed from the token), so it survives restarts and needs no server state;
// changing the token (SetToken) invalidates every session. Failed logins are rate limited.

using System.Security.Cryptography;
using System.Text;

namespace BleSnifferStudio.Host;

/// <summary>
/// Token check, cookie signing and login throttling.
/// </summary>
public sealed class WebAuth
{
    /// <summary>
    /// Name of the session cookie.
    /// </summary>
    public const string CookieName = "bss_session";

    /// <summary>
    /// Lifetime of a session.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private const int MaxFailures = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(1);

    // token, signing key and generation as one immutable value: a regenerate swaps it atomically
    private sealed record State(string? Token, byte[]? Key, int Generation);

    private volatile State _state;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _failures = [];
    private readonly object _lock = new();

    /// <summary>
    /// Creates the authenticator; a null token switches authentication off.
    /// </summary>
    public WebAuth(string? token, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _state = Make(token, 0);
    }

    /// <summary>
    /// True when a token is required.
    /// </summary>
    public bool Required => _state.Token is not null;

    /// <summary>
    /// Counts the token changes; a circuit that started under an older generation has to log in again.
    /// </summary>
    public int Generation => _state.Generation;

    /// <summary>
    /// Replaces the token: every session cookie signed with the old one becomes invalid at once.
    /// </summary>
    public void SetToken(string? token) => _state = Make(token, _state.Generation + 1);

    // Derives the signing key from the token.
    private static State Make(string? token, int generation) => new(token,
        token is null ? null : HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), "ble-sniffer-studio web session v1"u8), generation);

    /// <summary>
    /// Constant time token comparison.
    /// </summary>
    public bool TokenMatches(string supplied) => _state.Token is not { } token
        || CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied)), SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// A new session cookie value.
    /// </summary>
    public string IssueCookie()
    {
        var expiry = (_time.GetUtcNow() + Lifetime).ToUnixTimeSeconds().ToString();
        return expiry + "." + Sign(_state, expiry);
    }

    /// <summary>
    /// True when the cookie value is genuine and not expired (always true without a token).
    /// </summary>
    public bool CookieValid(string? cookie)
    {
        var state = _state; // one consistent token / key pair for the whole check
        if (state.Token is null)
        {
            return true;
        }

        var parts = cookie?.Split('.');
        if (parts is not { Length: 2 } || !long.TryParse(parts[0], out var expiry))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(state, parts[0])), Encoding.ASCII.GetBytes(parts[1]))
            && expiry > _time.GetUtcNow().ToUnixTimeSeconds();
    }

    /// <summary>
    /// True when <paramref name="client"/> has used up its failed login attempts.
    /// </summary>
    public bool IsThrottled(string client)
    {
        lock (_lock)
        {
            var count = Recent(client).Count;
            if (count == 0)
            {
                _failures.Remove(client); // idle clients (e.g. a network scan) must not accumulate
            }

            return count >= MaxFailures;
        }
    }

    /// <summary>
    /// Remembers a failed login of <paramref name="client"/>.
    /// </summary>
    public void RecordFailure(string client)
    {
        lock (_lock)
        {
            Recent(client).Enqueue(_time.GetUtcNow());
        }
    }

    // Failures of the client inside the window (older ones are dropped).
    private Queue<DateTimeOffset> Recent(string client)
    {
        if (!_failures.TryGetValue(client, out var queue))
        {
            _failures[client] = queue = new Queue<DateTimeOffset>();
        }

        while (queue.Count > 0 && _time.GetUtcNow() - queue.Peek() > FailureWindow)
        {
            queue.Dequeue();
        }

        return queue;
    }

    private static string Sign(State state, string value) => Convert.ToHexString(HMACSHA256.HashData(state.Key!, Encoding.ASCII.GetBytes(value)));
}
