// Authentication of the web UI: the MCP token is exchanged for a signed session cookie.
//
// The login can be switched off and on at run time (default off): while it is off the web UI is open for the names a
// person types on the LAN (see RequestHardening.OpenLoginHost); /mcp is not affected and always needs the token.
//
// The cookie is stateless (expiry + HMAC keyed from the token), so it survives restarts and needs no server state;
// changing the token (SetToken) invalidates every session. Failed logins are rate limited.

using System.Security.Cryptography;
using System.Text;

namespace BleSnifferStudio.Host;

/// <summary>
/// Token check, cookie signing, login throttling and the run-time switch of the login requirement.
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
    private volatile bool _required;
    private int _switchOns; // counts the switch-ons: anonymous pages opened while the login was off must leave
    private readonly IHostIdentity _identity;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _failures = [];
    private readonly object _lock = new();

    /// <summary>
    /// Creates the authenticator; a null token switches authentication off for good (<c>--no-auth</c>).
    /// </summary>
    /// <param name="token">The access token, null for no authentication at all.</param>
    /// <param name="required">True when the login is switched on (<c>[web] require_login</c>).</param>
    /// <param name="time">Clock, replaceable in tests.</param>
    /// <param name="machineName">Test shortcut: a fixed machine name without suffixes and addresses (ignored when <paramref name="identity"/> is given).</param>
    /// <param name="identity">Own name, DNS suffixes and addresses for the host rule (default: the real, cached ones).</param>
    public WebAuth(string? token, bool required = false, TimeProvider? time = null, string? machineName = null, IHostIdentity? identity = null)
    {
        _time = time ?? TimeProvider.System;
        _identity = identity ?? (machineName is null ? new SystemHostIdentity(watchNetwork: true) : new FixedHostIdentity(machineName));
        _state = Make(token, 0);
        _required = required;
    }

    /// <summary>
    /// True when the login is switched on (and there is a token to log in with).
    /// </summary>
    public bool Required => _required && _state.Token is not null;

    /// <summary>
    /// True when a token exists, so a login is possible at all (false with <c>--no-auth</c>).
    /// </summary>
    public bool Available => _state.Token is not null;

    /// <summary>
    /// Counts the token changes and the switch-ons; a circuit that started under an older generation has to log in again.
    /// </summary>
    public int Generation => _state.Generation + Volatile.Read(ref _switchOns);

    /// <summary>
    /// Switches the login requirement on or off. Switching on ends every page that was opened without a login.
    /// </summary>
    public void SetRequired(bool required)
    {
        if (required && !_required)
        {
            Interlocked.Increment(ref _switchOns);
        }

        _required = required;
    }

    /// <summary>
    /// True when a request for this Host has to present a valid session: the login is on, or it is off but the name is
    /// not one the login waiver covers.
    /// </summary>
    public bool NeedsLogin(string hostHeader) => Available && (_required || !RequestHardening.OpenLoginHost(hostHeader, _identity));

    /// <summary>
    /// True when the request may use the web UI: no login is needed for its Host, or its cookie is valid.
    /// </summary>
    public bool Authenticated(string? cookie, string hostHeader) => !NeedsLogin(hostHeader) || CookieValid(cookie);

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
    /// True when the cookie value is genuine and not expired (always true without a token). Independent of the switch:
    /// a cookie issued while the login was off stays valid after it is switched on.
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
