// The web login that can be switched off (default off): open mode, host rule, switching with persistence, /mcp unaffected.

using System.Net;
using System.Text;
using Autofac;
using BleSnifferStudio.Config;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class WebAccessTests
{
    private const string Foreign = "http://evil.example";

    // The one rule of this file: a client that neither follows redirects nor keeps cookies.
    private static HttpClient Client(HostRig rig) => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = rig.Http.BaseAddress };

    // Open web UI on a LAN listener (0.0.0.0) with the config file inside the throw-away directory of the rig.
    // The computer is called claude-pi in the fritz.box domain with the address 192.168.0.47.
    private static Task<HostRig> OpenRigAsync(bool lan = true, bool requireLogin = false) =>
        HostRig.StartAsync(web: true, tweak: s =>
        {
            s.Web.RequireLogin = requireLogin;
            s.Mcp.Host = lan ? "0.0.0.0" : "127.0.0.1";
            s.ConfigFile = Path.Combine(s.Sniffer.RecordDir, "config.toml");
        }, modules: new IdentityModule());

    // Registers the fixed identity of the test computer in place of the real one.
    private sealed class IdentityModule : Autofac.Module
    {
        protected override void Load(ContainerBuilder builder) =>
            builder.RegisterInstance<IHostIdentity>(HostRuleTests.Pi);
    }

    private static HttpRequestMessage Get(string url, string? host = null, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return request;
    }

    // A form post of the access switch with the own Origin and a fresh ticket.
    private static HttpRequestMessage Switch(HostRig rig, HttpClient http, bool required, string? cookie = null, string? origin = null, bool ticket = true)
    {
        var fields = new Dictionary<string, string> { ["required"] = required ? "true" : "false" };
        if (ticket)
        {
            fields["ticket"] = rig.App.Container.Resolve<TokenService>().CreateRegenerateTicket();
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/settings/access/login") { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("Origin", origin ?? http.BaseAddress!.GetLeftPart(UriPartial.Authority));
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return request;
    }

    private static string ConfigText(HostRig rig) => File.Exists(Path.Combine(rig.Dir, "config.toml")) ? File.ReadAllText(Path.Combine(rig.Dir, "config.toml")) : "";

    /// <summary>
    /// A fresh <see cref="Settings"/> and a config file without the key both mean: the login is off.
    /// </summary>
    [Fact]
    public void LoginIsOffByDefaultAndWithoutTheKey()
    {
        Assert.False(new Settings().Web.RequireLogin);
        var dir = Directory.CreateTempSubdirectory("bss-access-").FullName;
        Assert.False(SettingsLoader.Build([], null, dir).Web.RequireLogin);
        var file = Path.Combine(dir, "config.toml");
        File.WriteAllText(file, "[web]\nenabled = true\n");
        Assert.False(SettingsLoader.Build(SettingsLoader.ReadFile(file), file, dir).Web.RequireLogin);
        File.WriteAllText(file, "[web]\nrequire_login = true\n");
        Assert.True(SettingsLoader.Build(SettingsLoader.ReadFile(file), file, dir).Web.RequireLogin);
    }

    /// <summary>
    /// Open mode: pages, the circuit and downloads need no cookie, also on a LAN listener.
    /// </summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/settings")]
    [InlineData("/login")]
    public async Task OpenModeServesPagesWithoutCookie(string path)
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var response = await http.SendAsync(Get(path));
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"{path} -> {(int)response.StatusCode}");
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.Equal("/", response.Headers.Location!.OriginalString); // /login has nothing to ask for
        }

        using var download = await http.SendAsync(Get("/download/missing.pcapng")); // 404 = reached the endpoint (closed would be 401)
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    /// <summary>
    /// The names a person types on the LAN keep the page open: IP literal, localhost, the machine name as first label.
    /// </summary>
    [Theory]
    [InlineData("127.0.0.1:8780")]
    [InlineData("192.168.0.47")]
    [InlineData("claude-pi.fritz.box.")]
    [InlineData("localhost")]
    [InlineData("[::1]:8780")]
    public async Task OpenModeAcceptsIpLiteralsAndLocalhost(string host)
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var response = await http.SendAsync(Get("/", host));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// A foreign Host (DNS rebinding) still gets the login page, also while the login is off; the real login works there.
    /// </summary>
    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:8780")]
    [InlineData("claude-pi.evil.example.com")]
    [InlineData("claude-pi.evil.example")]
    [InlineData("claude-pi.fritz.box.evil.example")]
    public async Task OpenModeRefusesForeignHost(string host)
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var page = await http.SendAsync(Get("/", host));
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/login", page.Headers.Location!.OriginalString);
        using var login = await http.SendAsync(Get("/login", host));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("Access token", await login.Content.ReadAsStringAsync());
        using var circuit = await http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/_blazor/negotiate") { Headers = { Host = host } });
        Assert.Equal(HttpStatusCode.Unauthorized, circuit.StatusCode);
    }

    /// <summary>
    /// The Origin check on the circuit and on state-changing posts stays in force while the login is off.
    /// </summary>
    [Fact]
    public async Task OriginRuleStaysInForceWhileOpen()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        var negotiate = new HttpRequestMessage(HttpMethod.Post, "/_blazor/negotiate");
        negotiate.Headers.Add("Origin", Foreign);
        using var circuit = await http.SendAsync(negotiate);
        Assert.Equal(HttpStatusCode.Forbidden, circuit.StatusCode);
        using var foreignSwitch = await http.SendAsync(Switch(rig, http, true, origin: Foreign));
        Assert.Equal(HttpStatusCode.Forbidden, foreignSwitch.StatusCode);
        using var nullSwitch = await http.SendAsync(Switch(rig, http, true, origin: "null"));
        Assert.Equal(HttpStatusCode.Forbidden, nullSwitch.StatusCode);
        Assert.False(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
    }

    /// <summary>
    /// /mcp keeps requiring the bearer token while the web login is off; /healthz stays open.
    /// </summary>
    [Fact]
    public async Task McpStillNeedsTheTokenWhileTheLoginIsOff()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var anonymous = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        using var denied = await http.SendAsync(anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var health = await http.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.False((await rig.CallAsync("status")).IsError); // with the token it works
    }

    /// <summary>
    /// Every settings topic path can be opened directly (reload, bookmark): HTML, never a 405 from a POST endpoint.
    /// </summary>
    [Fact]
    public async Task EverySettingsTopicPathServesThePageForGet()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        foreach (var node in BleSnifferStudio.UI.SettingsPanel.SettingsTree.All)
        {
            using var response = await http.SendAsync(Get("/settings/" + node.Path));
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"/settings/{node.Path} -> {(int)response.StatusCode}");
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        }
    }

    /// <summary>
    /// A GET on the switch endpoint changes nothing: it answers 405 and the login stays off.
    /// </summary>
    [Fact]
    public async Task GetOnTheSwitchEndpointChangesNothing()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var response = await http.SendAsync(Get("/settings/access/login"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.False(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
    }

    /// <summary>
    /// Switching on persists first, gives the calling browser its cookie, and takes effect at once; an anonymous
    /// browser is locked out afterwards.
    /// </summary>
    [Fact]
    public async Task SwitchingOnPersistsKeepsTheCallerLoggedInAndLocksOthersOut()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        using var response = await http.SendAsync(Switch(rig, http, true));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/settings/access/token?access=on", response.Headers.Location!.OriginalString); // the leaf that shows the message
        var cookie = response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        Assert.Contains("require_login = true", ConfigText(rig));
        Assert.True(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
        using var anonymous = await http.SendAsync(Get("/settings"));
        Assert.Equal("/login", anonymous.Headers.Location!.OriginalString);
        using var caller = await http.SendAsync(Get("/settings", cookie: cookie));
        Assert.Equal(HttpStatusCode.OK, caller.StatusCode);
    }

    /// <summary>
    /// While the login is on an anonymous post cannot switch it off; the logged-in session can, and it persists.
    /// </summary>
    [Fact]
    public async Task OnlyALoggedInSessionSwitchesTheLoginOff()
    {
        await using var rig = await OpenRigAsync(requireLogin: true);
        using var http = Client(rig);
        using var anonymous = await http.SendAsync(Switch(rig, http, false));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
        using var login = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", HostRig.Token)]));
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        using var noTicket = await http.SendAsync(Switch(rig, http, false, cookie, ticket: false));
        Assert.Equal(HttpStatusCode.Forbidden, noTicket.StatusCode);
        using var off = await http.SendAsync(Switch(rig, http, false, cookie));
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        Assert.Equal("/settings/access/token?access=off", off.Headers.Location!.OriginalString);
        Assert.Contains("require_login = false", ConfigText(rig));
        using var open = await http.SendAsync(Get("/settings"));
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
    }

    /// <summary>
    /// A config file that cannot be written leaves the running state unchanged (persist first).
    /// </summary>
    [Fact]
    public async Task FailedSaveLeavesTheRunningStateUnchanged()
    {
        await using var rig = await OpenRigAsync();
        using var http = Client(rig);
        Directory.CreateDirectory(Path.Combine(rig.Dir, "config.toml")); // a directory where the file should be
        using var response = await http.SendAsync(Switch(rig, http, true));
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
        using var stillOpen = await http.SendAsync(Get("/settings"));
        Assert.Equal(HttpStatusCode.OK, stillOpen.StatusCode);
    }

    /// <summary>
    /// <c>--require-login</c> forces the login on: switching it off is refused.
    /// </summary>
    [Fact]
    public async Task ForcedLoginCannotBeSwitchedOff()
    {
        await using var rig = await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.Web.RequireLogin = true;
            s.RequireLoginForced = true;
            s.ConfigFile = Path.Combine(s.Sniffer.RecordDir, "config.toml");
        });
        using var http = Client(rig);
        using var login = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", HostRig.Token)]));
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        using var off = await http.SendAsync(Switch(rig, http, false, cookie));
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
        Assert.True(rig.App.Container.Resolve<Settings>().Web.RequireLogin);
    }

    /// <summary>
    /// A page that was open while the login was off must leave after the switch-on (the generation moves).
    /// </summary>
    [Fact]
    public async Task SwitchingOnMovesTheGeneration()
    {
        await using var rig = await OpenRigAsync();
        var tokens = rig.App.Container.Resolve<TokenService>();
        var before = tokens.Generation;
        tokens.SetLoginRequired(true);
        Assert.NotEqual(before, tokens.Generation);
        var after = tokens.Generation;
        tokens.SetLoginRequired(false);
        Assert.Equal(after, tokens.Generation);
    }

    /// <summary>
    /// The startup output names plain URLs while the login is off and one-time links while it is on.
    /// </summary>
    [Fact]
    public async Task StartupAddressesFollowTheLoginSwitch()
    {
        await using var open = await OpenRigAsync();
        Assert.Empty(open.App.CreateLoginLinks(TimeSpan.FromMinutes(1)));
        Assert.NotEmpty(open.App.PlainUrls());
        Assert.DoesNotContain("code=", string.Concat(open.App.PlainUrls()));
        await using var closed = await OpenRigAsync(requireLogin: true);
        Assert.Empty(closed.App.PlainUrls());
        Assert.NotEmpty(closed.App.CreateLoginLinks(TimeSpan.FromMinutes(1)));
    }
}
