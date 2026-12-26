// The stored access token, one-time login links, regenerate and what must never leak.

using System.Net;
using System.Text.Json.Nodes;
using Autofac;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using BleSnifferStudio.Cli;
using BleSnifferStudio.Config;
using BleSnifferStudio.Host.Composition;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class TokenAndLoginTests
{
    // Time that only moves when the test says so.
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    // A rig whose token is the stored one (data directory in a temp folder), so it can be regenerated.
    private static Task<HostRig> StoredRigAsync(string dataDir, TokenSource source = TokenSource.Stored, Action<Settings>? more = null) => HostRig.StartAsync(web: true, tweak: s =>
    {
        s.DataDir = dataDir;
        s.TokenSource = source;
        s.TokenOrigin = "test";
        if (source == TokenSource.Stored)
        {
            new TokenStore(dataDir).Set(HostRig.Token);
        }

        more?.Invoke(s);
    });

    private static string TempDir() => Directory.CreateTempSubdirectory("bss-tok-").FullName;

    private static HttpClient Client(HostRig rig) => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = rig.Http.BaseAddress };

    private static string CookieOf(HttpResponseMessage response) => response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

    private static HttpRequestMessage Form(HttpClient http, string url, Dictionary<string, string> fields, string? cookie = null, bool origin = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (origin)
        {
            request.Headers.Add("Origin", http.BaseAddress!.GetLeftPart(UriPartial.Authority));
        }

        return request;
    }

    /// <summary>
    /// Codes work once, expire, are limited in number and are not stored in clear.
    /// </summary>
    [Fact]
    public void LoginCodesAreSingleUseExpiringAndLimited()
    {
        var time = new ManualTime();
        var codes = new LoginCodes(time);
        var code = codes.Create(TimeSpan.FromMinutes(5));
        Assert.True(codes.TryConsume(code));
        Assert.False(codes.TryConsume(code)); // single use
        var late = codes.Create(TimeSpan.FromMinutes(5));
        time.Advance(TimeSpan.FromMinutes(6));
        Assert.False(codes.TryConsume(late)); // expired
        Assert.False(codes.TryConsume("")); // nothing
        Assert.False(codes.TryConsume("guess"));
        var first = codes.Create(TimeSpan.FromHours(1));
        for (var i = 0; i < LoginCodes.MaxOutstanding; i++)
        {
            codes.Create(TimeSpan.FromHours(1));
        }

        Assert.False(codes.TryConsume(first)); // the oldest was dropped: the store cannot be flooded
        Assert.Matches("^[A-Za-z0-9_-]{22}$", codes.Create(TimeSpan.FromHours(1))); // 128 bit base64url
    }

    /// <summary>
    /// A GET of the login link only shows the form (it must not burn the code); the POST logs in once, the second use fails.
    /// </summary>
    [Fact]
    public async Task LoginLinkWorksOnceAndTheGetDoesNotConsumeIt()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var code = rig.App.Container.Resolve<TokenService>().CreateLoginCode(TimeSpan.FromMinutes(5));
        for (var i = 0; i < 3; i++) // link previewers, scanners: any number of GETs
        {
            var page = await http.GetStringAsync($"/login?code={code}");
            Assert.Contains($"name=\"code\" value=\"{code}\"", page);
            Assert.DoesNotContain("name=\"token\"", page);
        }

        using var ok = await http.SendAsync(Form(http, "/login", new() { ["code"] = code }));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.StartsWith(WebAuth.CookieName + "=", CookieOf(ok));
        using var again = await http.SendAsync(Form(http, "/login", new() { ["code"] = code }));
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        using var withCookie = new HttpRequestMessage(HttpMethod.Get, "/status");
        withCookie.Headers.Add("Cookie", CookieOf(ok));
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(withCookie)).StatusCode); // the session works
    }

    /// <summary>
    /// Guessing codes is rate limited like guessing tokens, and a login post needs a matching Origin.
    /// </summary>
    [Fact]
    public async Task CodeGuessingIsThrottledAndOriginIsChecked()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await http.SendAsync(Form(http, "/login", new() { ["code"] = "wrong" + i }));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        var code = rig.App.Container.Resolve<TokenService>().CreateLoginCode(TimeSpan.FromMinutes(5));
        using var throttled = await http.SendAsync(Form(http, "/login", new() { ["code"] = code }));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode); // even a valid code waits
        using var foreign = new HttpRequestMessage(HttpMethod.Post, "/login") { Content = new FormUrlEncodedContent([new("code", code)]) };
        foreign.Headers.Add("Origin", "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(foreign)).StatusCode);
    }

    /// <summary>
    /// Regenerate: the old token and the old sessions stop working at once, the requesting browser gets a new
    /// session, MCP needs the new token, and the form is protected (session, Origin, one-time ticket).
    /// </summary>
    [Fact]
    public async Task RegenerateReplacesTheTokenEverywhere()
    {
        var dir = TempDir();
        await using var rig = await StoredRigAsync(dir);
        using var http = Client(rig);
        using var login = await http.SendAsync(Form(http, "/login", new() { ["token"] = HostRig.Token }));
        var oldCookie = CookieOf(login);
        var tokens = rig.App.Container.Resolve<TokenService>();
        var generation = tokens.Generation;

        // protection of the form
        var ticket = tokens.CreateRegenerateTicket();
        using (var noSession = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = ticket })))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode); // a form post without a session is refused outright
        }

        using (var noOrigin = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, oldCookie, origin: false)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noOrigin.StatusCode);
        }

        using (var noTicket = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = "tforged" }, oldCookie)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noTicket.StatusCode);
        }

        using (var get = new HttpRequestMessage(HttpMethod.Get, "/settings/token/regenerate"))
        {
            get.Headers.Add("Cookie", oldCookie);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.SendAsync(get)).StatusCode);
        }

        Assert.Equal(HostRig.Token, new TokenStore(dir).Read()); // nothing happened so far
        using var done = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, oldCookie));
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Equal("/settings/access/token?regenerated=1", done.Headers.Location!.OriginalString);
        var newToken = new TokenStore(dir).Read()!;
        Assert.NotEqual(HostRig.Token, newToken);
        Assert.NotEqual(generation, tokens.Generation);

        using (var reused = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, CookieOf(done))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, reused.StatusCode); // a ticket is single use
        }

        // old session and old token are dead, new ones work
        using (var oldSession = new HttpRequestMessage(HttpMethod.Get, "/status"))
        {
            oldSession.Headers.Add("Cookie", oldCookie);
            Assert.Equal("/login", (await http.SendAsync(oldSession)).Headers.Location!.OriginalString);
        }

        using (var newSession = new HttpRequestMessage(HttpMethod.Get, "/status"))
        {
            newSession.Headers.Add("Cookie", CookieOf(done));
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(newSession)).StatusCode);
        }

        using var oldMcp = rig.Post("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Http.SendAsync(oldMcp)).StatusCode);
        using var newMcp = rig.Post("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", token: newToken);
        Assert.Equal(HttpStatusCode.OK, (await rig.Http.SendAsync(newMcp)).StatusCode);
    }

    /// <summary>
    /// A token from the environment or a token file is shown as such, cannot be regenerated, but can be taken over into the store.
    /// </summary>
    [Theory]
    [InlineData(TokenSource.Environment)]
    [InlineData(TokenSource.File)]
    public async Task ForeignTokensCannotBeRegeneratedButCanBeAdopted(TokenSource source)
    {
        var dir = TempDir();
        await using var rig = await StoredRigAsync(dir, source);
        var tokens = rig.App.Container.Resolve<TokenService>();
        var view = tokens.View();
        Assert.False(view.CanRegenerate);
        Assert.NotNull(view.BlockedReason);
        Assert.DoesNotContain(HostRig.Token, view.Masked);
        Assert.Throws<InvalidOperationException>(tokens.RegenerateNow);
        using var http = Client(rig);
        using var login = await http.SendAsync(Form(http, "/login", new() { ["token"] = HostRig.Token }));
        using var attempt = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = tokens.CreateRegenerateTicket() }, CookieOf(login)));
        Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode);
        Assert.True(tokens.CanAdopt);
        Assert.Null(new TokenStore(dir).Read());
        tokens.Adopt();
        Assert.Equal(HostRig.Token, new TokenStore(dir).Read()); // the same token, now stored
    }

    /// <summary>
    /// Neither the token nor a login code nor a ticket appears in the activity log or the log file; the MCP side
    /// has no tool for tokens or settings and no result contains the token.
    /// </summary>
    [Fact]
    public async Task SecretsNeverReachLogsOrMcp()
    {
        var dir = TempDir();
        var logFile = Path.Combine(dir, "app.log");
        var rig = await StoredRigAsync(dir, more: s => s.Log.File = logFile);
        var tokens = rig.App.Container.Resolve<TokenService>();
        using var http = Client(rig);
        var code = tokens.CreateLoginCode(TimeSpan.FromMinutes(5));
        using var byCode = await http.SendAsync(Form(http, "/login", new() { ["code"] = code }));
        using var wrong = await http.SendAsync(Form(http, "/login", new() { ["token"] = "not-the-token" }));
        var (oldStatus, _) = await rig.CallAsync("status");
        var ticket = tokens.CreateRegenerateTicket();
        using var regen = await http.SendAsync(Form(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, CookieOf(byCode)));
        var newToken = new TokenStore(dir).Read()!;
        using var statusRequest = rig.Post("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"status","arguments":{}}}""", token: newToken);
        var status = await (await rig.Http.SendAsync(statusRequest)).Content.ReadAsStringAsync();
        using var listRequest = rig.Post("""{"jsonrpc":"2.0","id":8,"method":"tools/list"}""", token: newToken);
        var list = JsonNode.Parse(await (await rig.Http.SendAsync(listRequest)).Content.ReadAsStringAsync())!;
        var toolNames = list["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(toolNames, n => n.Contains("token", StringComparison.OrdinalIgnoreCase) || n.Contains("setting", StringComparison.OrdinalIgnoreCase)
            || n.Contains("password", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("link", status); // a real status answer
        foreach (var answer in new[] { status, oldStatus.ToJsonString() })
        {
            Assert.DoesNotContain(newToken, answer);
            Assert.DoesNotContain(HostRig.Token, answer);
        }

        var activity = string.Join("\n", rig.App.Container.Resolve<ActivityLog>().Lines());
        await rig.DisposeAsync(); // flushes the log file
        var file = HostRig.ReadShared(logFile);
        foreach (var secret in new[] { HostRig.Token, newToken, code, ticket, ticket[1..] })
        {
            Assert.DoesNotContain(secret, activity);
            Assert.DoesNotContain(secret, file);
        }

        Assert.Contains("regenerated", file); // the event is logged, not the value
    }

    /// <summary>
    /// The antiforgery keys are persisted in the data directory and reused by the next run; the framework's
    /// antiforgery noise after a restart is filtered.
    /// </summary>
    [Fact]
    public async Task KeysSurviveARestart()
    {
        var dir = TempDir();
        await using (var first = await StoredRigAsync(dir))
        {
            using var http = Client(first);
            await http.GetStringAsync("/login"); // any request makes the data protection stack create its key
            first.App.Container.Resolve<WebServer>().Services!.GetRequiredService<IDataProtectionProvider>().CreateProtector("probe").Protect("x");
        }

        var keys = Directory.GetFiles(Path.Combine(dir, "keys"), "key-*.xml");
        Assert.Single(keys);
        await using (var second = await StoredRigAsync(dir))
        {
            second.App.Container.Resolve<WebServer>().Services!.GetRequiredService<IDataProtectionProvider>().CreateProtector("probe").Protect("x");
        }

        Assert.Single(Directory.GetFiles(Path.Combine(dir, "keys"), "key-*.xml")); // reused, no second key
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(dir, "keys")));
        }
    }

    /// <summary>
    /// Which host names a login link uses for the common bind addresses.
    /// </summary>
    [Fact]
    public void LoginLinkHosts()
    {
        var lan = new[] { IPAddress.Parse("192.168.0.20") };
        Assert.Equal(["localhost"], LoginLinks.Hosts("127.0.0.1", lan, "PC"));
        Assert.Equal(["pc", "192.168.0.20"], LoginLinks.Hosts("0.0.0.0", lan, "PC"));
        Assert.Equal(["10.0.0.5"], LoginLinks.Hosts("10.0.0.5", lan, "PC"));
    }

    /// <summary>
    /// The CLI prints the login link to stderr only; it works and is not in the log file. --show-token and
    /// --regenerate-token work on the stored token.
    /// </summary>
    [Fact]
    public async Task CliPrintsTheLinkOnStderrOnlyAndManagesTheToken()
    {
        var home = TempDir();
        var env = new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = home };
        using var stop = new CancellationTokenSource();
        var stderr = new StringWriter();
        var stdout = new StringWriter();
        var ready = new TaskCompletionSource<StudioApp>();
        var run = CliRunner.RunAsync(["--simulate", "--require-login", "--mcp-port=0", "--record-dir", Path.Combine(home, "rec")], env, stdout, stderr, stop.Token,
            app => ready.TrySetResult(app));
        var app = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var line = stderr.ToString().Split('\n').Single(l => l.Contains("/login?code="));
        var link = line[(line.IndexOf("http", StringComparison.Ordinal))..].Trim();
        var code = link[(link.IndexOf("code=", StringComparison.Ordinal) + 5)..];
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri($"http://127.0.0.1:{app.Port}") };
        using var ok = await http.SendAsync(Form(http, "/login", new() { ["code"] = code }));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var activity = string.Join("\n", app.Container.Resolve<ActivityLog>().Lines());
        Assert.DoesNotContain(code, activity); // the link went to stderr, not through the logger
        stop.Cancel();
        Assert.Equal(0, await run);

        var stored = new StringWriter();
        Assert.Equal(0, await CliRunner.RunAsync(["--show-token"], env, stored, new StringWriter(), default));
        var token = stored.ToString().Trim();
        Assert.Equal(new TokenStore(Path.Combine(home, "ble-sniffer-studio")).Read(), token);
        var replaced = new StringWriter();
        Assert.Equal(0, await CliRunner.RunAsync(["--regenerate-token"], env, replaced, new StringWriter(), default));
        Assert.NotEqual(token, replaced.ToString().Trim());
    }
}
