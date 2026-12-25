// Component tests of the token card and the theme card (settings page).

using BleSnifferStudio.TestSupport;
using BleSnifferStudio.UI.Components;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BleSnifferStudio.UI.Tests;

public sealed class TokenCardTests : BunitContext
{
    private const string Secret = "0123456789abcdef-secret-token";

    // Records what the card asks of the token service.
    private sealed class FakeToken(TokenView view) : ITokenAccess
    {
        public int Generation => 0;

        public bool CanAdopt { get; set; }

        public bool LoginRequired { get; set; } = true;

        public bool LoginForced { get; set; }

        public List<bool> LoginSwitches { get; } = [];

        public void SetLoginRequired(bool required)
        {
            LoginSwitches.Add(required);
            LoginRequired = required;
        }

        public bool Adopted { get; private set; }

        public bool Regenerated { get; private set; }

        public TokenView View() => view;

        public string Reveal() => Secret;

        public string CreateLoginCode(TimeSpan ttl) => "CODE123";

        public string CreateRegenerateTicket() => "tTICKET";

        public void Adopt() => Adopted = true;

        public void RegenerateNow() => Regenerated = true;
    }

    private sealed class FakeClipboard(bool works) : IClipboardService
    {
        public List<string> Copied { get; } = [];

        public Task<bool> CopyAsync(string text)
        {
            Copied.Add(text);
            return Task.FromResult(works);
        }
    }

    private static readonly TokenView Stored = new(true, "stored", "stored token /home/x/mcp-token.txt", "0123\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022", true, null);

    private async Task<(IRenderedComponent<TokenCard> Cut, FakeToken Token)> RenderAsync(TokenView view, IClipboardService? clipboard = null, bool desktop = false, bool canAdopt = false, bool loginRequired = true, bool forced = false)
    {
        var rig = await EngineRig.CreateAsync();
        var token = new FakeToken(view) { CanAdopt = canAdopt, LoginRequired = loginRequired, LoginForced = forced };
        Services.AddLocalization().AddSingleton(new StudioContext(rig.Engine, new ActivityLog(), new StudioInfoView("http://127.0.0.1:8780/mcp", true, "x", rig.Dir, null), null, null,
            Token: token, Clipboard: clipboard, Desktop: desktop));
        return (Render<TokenCard>(), token);
    }

    /// <summary>
    /// The token itself is not in the page until Show or Copy; the source and its origin are.
    /// </summary>
    [Fact]
    public async Task ShowsSourceAndMaskedTokenOnly()
    {
        var (cut, _) = await RenderAsync(Stored);
        Assert.Contains("stored", cut.Markup);
        Assert.Contains("/home/x/mcp-token.txt", cut.Markup);
        Assert.DoesNotContain(Secret, cut.Markup);
        cut.FindAll("button").Single(b => b.TextContent == "Show").Click();
        Assert.Contains(Secret, cut.Markup);
        cut.FindAll("button").Single(b => b.TextContent == "Hide").Click();
        Assert.DoesNotContain(Secret, cut.Markup);
    }

    /// <summary>
    /// Copy uses the browser script; the command carries the address the browser used and the token.
    /// </summary>
    [Fact]
    public async Task CopyUsesTheBrowserScript()
    {
        var copied = new List<string>();
        JSInterop.Setup<bool>("studio.copy", i => { copied.Add((string)i.Arguments[0]!); return true; }).SetResult(true);
        var (cut, _) = await RenderAsync(Stored);
        cut.FindAll("button").Single(b => b.TextContent == "Copy token").Click();
        cut.FindAll("button").Single(b => b.TextContent == "Copy claude command").Click();
        Assert.Equal(Secret, copied[0]);
        Assert.StartsWith("claude mcp add --transport http ble-sniffer http://localhost/mcp", copied[1]);
        Assert.Contains($"Bearer {Secret}", copied[1]);
        Assert.Contains("Copied", cut.Find("[role=status]").TextContent);
        Assert.Empty(cut.FindAll("#copy-fallback"));
    }

    /// <summary>
    /// When the browser refuses to copy, the text is offered in a selectable field.
    /// </summary>
    [Fact]
    public async Task FailedCopyOffersTheTextForManualCopy()
    {
        JSInterop.Setup<bool>("studio.copy", _ => true).SetResult(false);
        var (cut, _) = await RenderAsync(Stored);
        cut.FindAll("button").Single(b => b.TextContent == "Copy token").Click();
        Assert.Equal(Secret, cut.Find("#copy-fallback").GetAttribute("value"));
        Assert.Contains("Ctrl+C", cut.Find("[role=status]").TextContent);
    }

    /// <summary>
    /// The desktop window copies through the native clipboard and regenerates by a direct call.
    /// </summary>
    [Fact]
    public async Task DesktopUsesTheNativeClipboardAndRegeneratesDirectly()
    {
        var clipboard = new FakeClipboard(true);
        var (cut, token) = await RenderAsync(Stored, clipboard, desktop: true);
        cut.FindAll("button").Single(b => b.TextContent == "Copy token").Click();
        Assert.Equal([Secret], clipboard.Copied);
        cut.FindAll("button").Single(b => b.TextContent == "Regenerate token...").Click();
        cut.FindAll("button").Single(b => b.TextContent == "Replace the token").Click();
        Assert.True(token.Regenerated);
    }

    /// <summary>
    /// In a browser the regenerate asks first and then posts a form with the one-time ticket.
    /// </summary>
    [Fact]
    public async Task BrowserRegenerateNeedsConfirmationAndPostsTheTicket()
    {
        var invocation = JSInterop.SetupVoid("studio.post", _ => true);
        var (cut, token) = await RenderAsync(Stored);
        cut.FindAll("button").Single(b => b.TextContent == "Regenerate token...").Click();
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "studio.post"); // nothing before the confirmation
        cut.FindAll("button").Single(b => b.TextContent == "Replace the token").Click();
        var post = Assert.Single(JSInterop.Invocations, i => i.Identifier == "studio.post");
        Assert.Equal("/settings/token/regenerate", post.Arguments[0]);
        Assert.Equal("tTICKET", ((Dictionary<string, string>)post.Arguments[1]!)["ticket"]);
        Assert.False(token.Regenerated);
        invocation.SetVoidResult();
    }

    /// <summary>
    /// With the login off the card warns, offers no login link and posts the switch-on form with a ticket.
    /// </summary>
    [Fact]
    public async Task LoginOffWarnsAndSwitchesOnByForm()
    {
        JSInterop.SetupVoid("studio.post", _ => true);
        var (cut, _) = await RenderAsync(Stored, loginRequired: false);
        Assert.Contains("Anyone who can reach this port", cut.Markup);
        Assert.DoesNotContain("Login link for another browser", cut.Markup);
        cut.FindAll("button").Single(b => b.TextContent == "Switch the login on").Click();
        var post = Assert.Single(JSInterop.Invocations, i => i.Identifier == "studio.post");
        Assert.Equal("/settings/access", post.Arguments[0]);
        var fields = (Dictionary<string, string>)post.Arguments[1]!;
        Assert.Equal("true", fields["required"]);
        Assert.Equal("tTICKET", fields["ticket"]);
    }

    /// <summary>
    /// The window switches directly; a login forced by the command line offers no switch.
    /// </summary>
    [Fact]
    public async Task DesktopSwitchesDirectly()
    {
        var (cut, token) = await RenderAsync(Stored, desktop: true);
        cut.FindAll("button").Single(b => b.TextContent == "Switch the login off").Click();
        Assert.Equal([false], token.LoginSwitches);
        Assert.Contains("The login is off.", cut.Markup);
    }

    /// <summary>
    /// A login forced by the command line offers no switch.
    /// </summary>
    [Fact]
    public async Task ForcedLoginHasNoSwitch()
    {
        var (forced, _) = await RenderAsync(Stored, forced: true);
        Assert.Contains("--require-login", forced.Markup);
        Assert.DoesNotContain(forced.FindAll("button"), b => b.TextContent.StartsWith("Switch the login", StringComparison.Ordinal));
    }

    /// <summary>
    /// A token from the environment says so, cannot be regenerated and offers the takeover into the store.
    /// </summary>
    [Fact]
    public async Task EnvironmentTokenOffersTakeover()
    {
        var env = new TokenView(true, "environment", "environment variable BLE_SNIFFER_MCP_TOKEN", "0123\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022", false, "The token comes from the environment.");
        var (cut, token) = await RenderAsync(env, canAdopt: true);
        Assert.Contains("BLE_SNIFFER_MCP_TOKEN", cut.Markup);
        Assert.DoesNotContain("Regenerate token...", cut.Markup);
        Assert.Contains("Cannot be regenerated", cut.Markup);
        cut.FindAll("button").Single(b => b.TextContent == "Take over into the store").Click();
        Assert.True(token.Adopted);
    }

    /// <summary>
    /// Without a token the card says that authentication is off and offers no token buttons.
    /// </summary>
    [Fact]
    public async Task NoTokenMeansAuthenticationOff()
    {
        var (cut, _) = await RenderAsync(new TokenView(false, "none", "authentication is off", "", false, null));
        Assert.Contains("Authentication is", cut.Markup);
        Assert.Empty(cut.FindAll("button"));
    }

    /// <summary>
    /// The theme card sets the theme through the browser script and marks the active choice.
    /// </summary>
    [Fact]
    public void ThemeCardSwitchesTheme()
    {
        Services.AddLocalization();
        JSInterop.Setup<string>("studio.getTheme").SetResult("light");
        JSInterop.SetupVoid("studio.setTheme", _ => true).SetVoidResult();
        var cut = Render<ThemeCard>();
        cut.WaitForAssertion(() => Assert.Equal("true", cut.FindAll("button").Single(b => b.TextContent == "Light").GetAttribute("aria-checked")));
        cut.FindAll("button").Single(b => b.TextContent == "Dark").Click();
        Assert.Equal("dark", Assert.Single(JSInterop.Invocations, i => i.Identifier == "studio.setTheme").Arguments[0]);
        Assert.Equal("true", cut.FindAll("button").Single(b => b.TextContent == "Dark").GetAttribute("aria-checked"));
    }
}
