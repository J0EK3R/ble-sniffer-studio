// Origin rules of the four form posts (login, login code, logout, new token) and the Referrer-Policy they depend on.

using System.Net;
using Autofac;
using BleSnifferStudio.Config;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class FormOriginTests
{
    private const string Foreign = "http://evil.example";

    private static HttpClient Client(HostRig rig) => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = rig.Http.BaseAddress };

    // A form post carrying exactly the given Origin value (null = no Origin header), optionally with a session cookie.
    private static HttpRequestMessage Post(HttpClient http, string url, Dictionary<string, string> fields, string? origin, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return request;
    }

    private static string Own(HttpClient http) => http.BaseAddress!.GetLeftPart(UriPartial.Authority);

    private static string CookieOf(HttpResponseMessage response) => response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

    private static async Task<HostRig> StoredRigAsync()
    {
        var dir = Directory.CreateTempSubdirectory("bss-origin-").FullName;
        return await HostRig.StartAsync(web: true, tweak: s =>
        {
            s.DataDir = dir;
            s.TokenSource = TokenSource.Stored;
            s.TokenOrigin = "test";
            new TokenStore(dir).Set(HostRig.Token);
        });
    }

    /// <summary>
    /// Login by token: the own Origin (what a browser sends with a form of this page) logs in; <c>null</c> (what
    /// <c>Referrer-Policy: no-referrer</c> provoked) and a foreign Origin are refused.
    /// </summary>
    [Fact]
    public async Task TokenLoginNeedsTheOwnOrigin()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        foreach (var origin in new[] { "null", Foreign })
        {
            using var refused = await http.SendAsync(Post(http, "/login", new() { ["token"] = HostRig.Token }, origin));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var ok = await http.SendAsync(Post(http, "/login", new() { ["token"] = HostRig.Token }, Own(http)));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Contains("bss_session", ok.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Login by one-time code: refused Origins do not burn the code; the own Origin consumes it.
    /// </summary>
    [Fact]
    public async Task CodeLoginNeedsTheOwnOrigin()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var code = rig.App.Container.Resolve<TokenService>().CreateLoginCode(TimeSpan.FromMinutes(5));
        foreach (var origin in new[] { "null", Foreign })
        {
            using var refused = await http.SendAsync(Post(http, "/login", new() { ["code"] = code }, origin));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var ok = await http.SendAsync(Post(http, "/login", new() { ["code"] = code }, Own(http)));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal("/", ok.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// Logout: only a post with the own Origin ends the session (the answer is a redirect either way); the cookie is
    /// deleted by the own post only.
    /// </summary>
    [Fact]
    public async Task LogoutNeedsTheOwnOrigin()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var login = await http.SendAsync(Post(http, "/login", new() { ["token"] = HostRig.Token }, Own(http)));
        var cookie = CookieOf(login);
        foreach (var origin in new[] { "null", Foreign })
        {
            using var ignored = await http.SendAsync(Post(http, "/logout", [], origin, cookie));
            Assert.False(ignored.Headers.Contains("Set-Cookie"));
        }

        using var ok = await http.SendAsync(Post(http, "/logout", [], Own(http), cookie));
        Assert.Contains("expires=", ok.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// New token: <c>null</c>, a foreign Origin and a missing Origin are refused and change nothing; the own Origin works.
    /// </summary>
    [Fact]
    public async Task RegenerateNeedsTheOwnOrigin()
    {
        await using var rig = await StoredRigAsync();
        using var http = Client(rig);
        using var login = await http.SendAsync(Post(http, "/login", new() { ["token"] = HostRig.Token }, Own(http)));
        var cookie = CookieOf(login);
        var tokens = rig.App.Container.Resolve<TokenService>();
        var ticket = tokens.CreateRegenerateTicket();
        foreach (var origin in new[] { "null", Foreign, null })
        {
            using var refused = await http.SendAsync(Post(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, origin, cookie));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var ok = await http.SendAsync(Post(http, "/settings/token/regenerate", new() { ["ticket"] = ticket }, Own(http), cookie));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode); // the ticket was not used up by the refused posts
    }

    /// <summary>
    /// The policy must not suppress the Origin of the own forms (<c>no-referrer</c> and <c>same-origin</c> differ exactly
    /// there in Chromium: only the first one sends <c>Origin: null</c>) and must still keep a login link from other sites.
    /// </summary>
    [Fact]
    public async Task ReferrerPolicyKeepsOwnOriginAndHidesTheLinkFromOthers()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        foreach (var url in new[] { "/healthz", "/login", "/login?code=abc" })
        {
            using var response = await http.GetAsync(url);
            Assert.Equal("same-origin", response.Headers.GetValues("Referrer-Policy").Single());
        }
    }
}
