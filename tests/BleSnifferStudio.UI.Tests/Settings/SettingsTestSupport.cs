// Shared set-up of the Settings page tests.

using BleSnifferStudio.Engine;
using BleSnifferStudio.UI.SettingsPanel;
using Bunit;
using Microsoft.Extensions.DependencyInjection;

namespace BleSnifferStudio.UI.Tests.SettingsPanel;

/// <summary>
/// Registers what the Settings page needs besides the <see cref="StudioContext"/>.
/// </summary>
public static class SettingsTestSupport
{
    /// <summary>
    /// Registers the draft and the view state (one of each per test, like one per tab) and lets JavaScript calls pass.
    /// </summary>
    public static void AddSettingsState(this BunitContext ctx)
    {
        ctx.Services.AddLocalization().AddScoped<SettingsDraft>();
        ctx.Services.AddScoped<SettingsViewState>();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>
    /// Registers a context with the given settings service (no refresh tick, so no render replaces a handler between a lookup and a click).
    /// </summary>
    public static StudioContext AddStudio(this BunitContext ctx, ISnifferEngine engine, string dir, ISettingsAccess? access, int refreshMs = 3_600_000, IFileActions? files = null,
        Func<System.Text.Json.Nodes.JsonObject?>? mqtt = null)
    {
        var context = new StudioContext(engine, new ActivityLog(), new StudioInfoView("http://127.0.0.1:8780/mcp", true, "x", dir, null), mqtt, null, Files: files,
            RefreshMs: refreshMs, Configuration: access);
        ctx.Services.AddLocalization().AddSingleton(context);
        ctx.AddSettingsState();
        return context;
    }
}
