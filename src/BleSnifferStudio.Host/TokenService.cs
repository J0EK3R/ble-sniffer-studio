// The access token at run time: what the settings page shows, copy, regenerate and login codes.

using System.Text.Json.Nodes;
using BleSnifferStudio.Config;
using BleSnifferStudio.UI;
using Microsoft.Extensions.Logging;

namespace BleSnifferStudio.Host;

/// <summary>
/// Implements <see cref="ITokenAccess"/> on top of the stored token. A regenerate swaps the token in the settings, the
/// session authenticator and the MCP handler in one call, so nothing keeps accepting the old one. The token is never
/// written to a log: only the fact that it changed is.
/// </summary>
public sealed class TokenService(Settings settings, string configPath, TokenStore? store, WebAuth? auth, McpHttp? http, LoginCodes tickets, ILogger log,
    Func<int>? port = null, Func<IReadOnlyList<LanCandidate>>? interfaces = null) : ITokenAccess
{
    // Tickets of the regenerate form live shortly: the form is posted right after the confirmation.
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);

    private readonly LoginCodes _codes = tickets;

    /// <inheritdoc />
    public int Generation => auth?.Generation ?? 0;

    /// <summary>
    /// The login codes of this application (the login page consumes them).
    /// </summary>
    internal LoginCodes Codes => _codes;

    /// <inheritdoc />
    public bool LoginRequired => settings.Web.RequireLogin;

    /// <inheritdoc />
    public bool LoginForced => settings.RequireLoginForced;

    /// <inheritdoc />
    public void SetLoginRequired(bool required)
    {
        if (!required && settings.RequireLoginForced)
        {
            throw new InvalidOperationException("the login is forced on by --require-login for this run");
        }

        // persist first: when the file cannot be written the exception leaves the running state untouched
        ConfigFileWriter.SaveSections(configPath, new JsonObject { ["web"] = new JsonObject { ["require_login"] = required } });
        settings.Web.RequireLogin = required;
        auth?.SetRequired(required);
        log.LogInformation("the web login was switched {State}", required ? "on" : "off");
    }

    /// <inheritdoc />
    public TokenView View()
    {
        if (settings.McpToken is not { } token)
        {
            return new TokenView(false, "none", "authentication is off", "", false, "no token is in use");
        }

        var (name, blocked) = settings.TokenSource switch
        {
            TokenSource.Environment => ("environment", "The token comes from the environment; change it there, or unset it to use the stored token."),
            TokenSource.File => ("token file", "The token comes from the token file; replace it there, or remove token_file to use the stored token."),
            _ => ("stored", null),
        };
        return new TokenView(true, name, settings.TokenOrigin, token[..Math.Min(4, token.Length)] + new string('\u2022', 8), blocked is null && store is not null, blocked);
    }

    /// <inheritdoc />
    public string Reveal() => settings.McpToken ?? "";

    /// <inheritdoc />
    public string CreateLoginCode(TimeSpan ttl) => _codes.Create(ttl);

    /// <inheritdoc />
    public string CreateRegenerateTicket() => "t" + _codes.Create(TicketLifetime);

    /// <summary>
    /// Consumes a regenerate ticket; true once per ticket.
    /// </summary>
    internal bool RedeemTicket(string? ticket) => ticket is { Length: > 1 } && ticket[0] == 't' && _codes.TryConsume(ticket[1..]);

    /// <inheritdoc />
    public bool CanAdopt => settings.McpToken is not null && settings.TokenSource is (TokenSource.Environment or TokenSource.File) && store is not null;

    /// <inheritdoc />
    public void Adopt()
    {
        if (!CanAdopt)
        {
            throw new InvalidOperationException("there is no token to take over");
        }

        store!.Set(settings.McpToken!);
        log.LogInformation("the access token was copied into the store {Path}", store.Path); // the path, never the value
    }

    /// <inheritdoc />
    public void RegenerateNow()
    {
        if (!View().CanRegenerate)
        {
            throw new InvalidOperationException("the token cannot be regenerated: " + (View().BlockedReason ?? "no store"));
        }

        var token = store!.Regenerate();
        settings.McpToken = token;
        auth?.SetToken(token); // every session cookie of the old token is invalid from here
        http?.SetToken(token); // MCP clients need the new one
        log.LogInformation("the access token was regenerated"); // the value never goes to a log
    }

    /// <inheritdoc />
    public McpAccessView McpAccess() => settings.McpToken is not { } token || settings.NoAuth
        ? McpAccessView.None
        : McpAccessBuilder.Build(settings.Mcp.Host, port?.Invoke() ?? 0, token, (interfaces ?? McpAccessBuilder.CurrentCandidates)()); // read now: the token may have been regenerated
}
