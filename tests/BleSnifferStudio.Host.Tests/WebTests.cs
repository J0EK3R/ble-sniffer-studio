// Web UI access control: login, session cookie, Origin rule, downloads and path traversal.

using System.Net;
using System.Text;
using BleSnifferStudio.TestSupport;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class WebTests
{
    // Client that neither follows redirects nor keeps cookies: every test sets exactly what it wants to send.
    private static HttpClient Client(HostRig rig)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        return new HttpClient(handler) { BaseAddress = rig.Http.BaseAddress };
    }

    private static async Task<string> LoginAsync(HttpClient http)
    {
        using var response = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", HostRig.Token)]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        return cookie.Split(';')[0];
    }

    private static HttpRequestMessage With(HttpMethod method, string url, string? cookie = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return request;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/devices")]
    [InlineData("/configure")]
    public async Task PagesRedirectToLoginWithoutSession(string path)
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var response = await http.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("/_framework/blazor.web.js")]
    [InlineData("/_blazor/negotiate")]
    [InlineData("/download/anything.pcapng")]
    public async Task SupportingEndpointsAreClosedWithoutSession(string path)
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var response = await http.SendAsync(With(path.Contains("negotiate") ? HttpMethod.Post : HttpMethod.Get, path));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LoginPageIsOpenAndLeaksNothing()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var response = await http.GetAsync("/login");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("name=\"token\"", html);
        Assert.DoesNotContain(HostRig.Token, html);
    }

    [Theory]
    [InlineData("/favicon.svg", "image/svg+xml")]
    [InlineData("/favicon.ico", "image/x-icon")]
    public async Task FaviconIsServedWithoutSessionAndLinkedOnTheLoginPage(string path, string type)
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        Assert.Contains($"href=\"{path}\"", await http.GetStringAsync("/login"));
        using var response = await http.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType!.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("/favicon.png")]
    [InlineData("/favicon.svg/devices")]
    [InlineData("/favicon.ico/")]
    [InlineData("/FAVICON.SVG")]
    public async Task OnlyTheExactFaviconPathsAreOpen(string path)
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var response = await http.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task FaviconIcoContainsAllSizes()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var ico = await http.GetByteArrayAsync("/favicon.ico");
        // ICO: type 1 at offset 2, entry count at 4, then 16 bytes per entry (width, height, ..., length at 8, offset at 12)
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        var sizes = new List<int>();
        for (var entry = 6; entry < 6 + (16 * BitConverter.ToUInt16(ico, 4)); entry += 16)
        {
            Assert.Equal(ico[entry], ico[entry + 1]);
            sizes.Add(ico[entry] == 0 ? 256 : ico[entry]); // one byte: 256 is stored as 0
            Assert.True(BitConverter.ToUInt32(ico, entry + 8) + BitConverter.ToUInt32(ico, entry + 12) <= ico.Length);
        }

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], sizes);
    }

    [Fact]
    public async Task WrongTokenIs401AndSetsNoCookie()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var response = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", "nope")]));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task LoginSetsHardenedCookieAndOpensThePages()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var login = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", HostRig.Token)]));
        var setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookie = setCookie.Split(';')[0];
        using var page = await http.SendAsync(With(HttpMethod.Get, "/", cookie));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("blazor", await page.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        using var script = await http.SendAsync(With(HttpMethod.Get, "/_blazor/negotiate", cookie));
        Assert.NotEqual(HttpStatusCode.Unauthorized, script.StatusCode);
    }

    [Fact]
    public async Task ForgedOrExpiredCookiesAreRejected()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var genuine = await LoginAsync(http);
        var value = genuine.Split('=')[1];
        var lastChar = value[^1] == '0' ? "1" : "0"; // the forgery must always differ from the genuine last character
        foreach (var forged in new[] { "bss_session=1.AAAA", "bss_session=" + value[..^1] + lastChar, "bss_session=99999999999.deadbeef", "bss_session=garbage" })
        {
            using var response = await http.SendAsync(With(HttpMethod.Get, "/", forged));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }

    [Fact]
    public async Task CookieSurvivesARestartBecauseItIsDerivedFromTheToken()
    {
        string cookie;
        await using (var first = await HostRig.StartAsync(web: true))
        {
            using var http = Client(first);
            cookie = await LoginAsync(http);
        }

        await using var second = await HostRig.StartAsync(web: true);
        using var again = Client(second);
        using var response = await again.SendAsync(With(HttpMethod.Get, "/", cookie));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task LoginFromForeignOriginIsRejected()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/login") { Content = new FormUrlEncodedContent([new("token", HostRig.Token)]) };
        request.Headers.Add("Origin", "http://evil.example");
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CircuitFromForeignOriginIsRejectedEvenWithSession()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var cookie = await LoginAsync(http);
        using var request = With(HttpMethod.Post, "/_blazor/negotiate?negotiateVersion=1", cookie);
        request.Headers.Add("Origin", "http://evil.example");
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task FailedLoginsAreThrottled()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", "nope")]));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var blocked = await http.PostAsync("/login", new FormUrlEncodedContent([new("token", HostRig.Token)]));
        Assert.Equal((HttpStatusCode)429, blocked.StatusCode); // even the right token waits
    }

    [Fact]
    public async Task LogoutClearsTheSession()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var cookie = await LoginAsync(http);
        using var response = await http.SendAsync(With(HttpMethod.Post, "/logout", cookie));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("bss_session=;", response.Headers.GetValues("Set-Cookie").Single());
    }

    [Fact]
    public async Task NoAuthModeNeedsNoLogin()
    {
        await using var rig = await HostRig.StartAsync(noAuth: true, web: true);
        using var http = Client(rig);
        using var response = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task McpKeepsBearerAuthAndIgnoresTheCookie()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        using var http = Client(rig);
        var cookie = await LoginAsync(http);
        using var withCookieOnly = With(HttpMethod.Post, "/mcp", cookie);
        withCookieOnly.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(withCookieOnly);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var health = await http.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task DownloadServesOnlyRecordingsOfTheRecordDirectory()
    {
        await using var rig = await HostRig.StartAsync(web: true);
        Directory.CreateDirectory(rig.Dir);
        await File.WriteAllBytesAsync(Path.Combine(rig.Dir, "ok.pcapng"), [1, 2, 3]);
        await File.WriteAllTextAsync(Path.Combine(rig.Dir, "notes.txt"), "secret");
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(rig.Dir)!, "bss-outside.pcapng"), "outside");
        try
        {
            using var http = Client(rig);
            var cookie = await LoginAsync(http);
            using var good = await http.SendAsync(With(HttpMethod.Get, "/download/ok.pcapng", cookie));
            Assert.Equal(HttpStatusCode.OK, good.StatusCode);
            Assert.Equal([1, 2, 3], await good.Content.ReadAsByteArrayAsync());
            Assert.Contains("attachment", good.Content.Headers.ContentDisposition!.ToString());
            foreach (var bad in new[]
                     {
                         "/download/notes.txt", "/download/../bss-outside.pcapng", "/download/..%2Fbss-outside.pcapng", "/download/%2e%2e/bss-outside.pcapng",
                         "/download/..%5Cbss-outside.pcapng", "/download/sub/ok.pcapng", "/download/missing.pcapng", "/download/%2Fetc%2Fpasswd",
                         "/download/ok.pcapng%00.txt", "/download/.pcapng",
                     })
            {
                using var response = await http.SendAsync(With(HttpMethod.Get, bad, cookie));
                Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{bad} -> {(int)response.StatusCode}");
            }
        }
        finally
        {
            File.Delete(Path.Combine(Path.GetDirectoryName(rig.Dir)!, "bss-outside.pcapng"));
        }
    }

    [Fact]
    public async Task WebCanBeSwitchedOff()
    {
        await using var rig = await HostRig.StartAsync(web: false);
        using var http = Client(rig);
        using var response = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
