// The embedding lock [web] block_embedding: default off (no frame headers), on (SAMEORIGIN + frame-ancestors), run-time switch.

using System.Net;
using Autofac;
using BleSnifferStudio.UI;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class WebEmbeddingTests
{
    private static Task<HostRig> RigAsync(bool block) => HostRig.StartAsync(web: true, tweak: s =>
    {
        s.Web.RequireLogin = false;
        s.Web.BlockEmbedding = block;
        s.ConfigFile = Path.Combine(s.Sniffer.RecordDir, "config.toml");
    });

    // Paths that cover a page, the login page, a static answer, the MCP handler and an error answer.
    private static readonly string[] Paths = ["/", "/login", "/favicon.svg", "/healthz", "/nothing-here.xyz"];

    private static async Task AssertFramingAsync(HostRig rig, bool blocked)
    {
        foreach (var path in Paths)
        {
            using var response = await rig.Http.GetAsync(path);
            Assert.Equal(blocked, response.Headers.Contains("X-Frame-Options"));
            var csp = response.Headers.TryGetValues("Content-Security-Policy", out var values) ? string.Join(";", values) : "";
            Assert.Equal(blocked, csp.Contains("frame-ancestors", StringComparison.Ordinal));
            if (blocked)
            {
                Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
                Assert.Equal("frame-ancestors 'self'", csp);
            }

            Assert.Equal("same-origin", response.Headers.GetValues("Referrer-Policy").Single()); // unchanged either way
        }
    }

    /// <summary>
    /// Default and missing key: no response carries a frame header (our own, antiforgery or Blazor CSP).
    /// </summary>
    [Fact]
    public async Task OffByDefaultSendsNoFrameHeaders()
    {
        Assert.False(new Config.Settings().Web.BlockEmbedding);
        await using var rig = await RigAsync(false);
        await AssertFramingAsync(rig, false);
    }

    /// <summary>
    /// On: every response, including the login page, carries both headers.
    /// </summary>
    [Fact]
    public async Task OnSendsBothHeadersEverywhere()
    {
        await using var rig = await RigAsync(true);
        await AssertFramingAsync(rig, true);
        await using var login = await HostRig.StartAsync(web: true, tweak: s => s.Web.BlockEmbedding = true); // login required rig
        using var page = await new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { BaseAddress = login.Http.BaseAddress }.GetAsync("/");
        Assert.Equal("SAMEORIGIN", page.Headers.GetValues("X-Frame-Options").Single());
    }

    /// <summary>
    /// The switch applies without a restart and is written to the config file first.
    /// </summary>
    [Fact]
    public async Task RunTimeSwitchPersistsAndApplies()
    {
        await using var rig = await RigAsync(false);
        var settings = rig.App.Container.Resolve<ISettingsAccess>();
        var on = await settings.SaveAsync(new Dictionary<string, string> { ["web.block_embedding"] = "true" }, false);
        Assert.True(on.Ok, on.Message);
        Assert.Empty(on.Restart);
        Assert.Contains("block_embedding = true", File.ReadAllText(Path.Combine(rig.Dir, "config.toml")));
        await AssertFramingAsync(rig, true);
        var off = await settings.SaveAsync(new Dictionary<string, string> { ["web.block_embedding"] = "false" }, false);
        Assert.True(off.Ok, off.Message);
        await AssertFramingAsync(rig, false);
    }
}
