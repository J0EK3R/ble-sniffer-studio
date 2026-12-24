// Reports "ui-rendered" to the startup log once the navigation of the shared layout is in the page.

using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// Invisible component next to the router. After its first render it polls the page for the navigation bar of MainLayout (the "Loading..."
/// placeholder and the Blazor error UI are not inside <c>#app nav</c>, so they cannot satisfy it) and writes <c>ui-rendered</c>; it gives up
/// after 30 s with <c>ui-not-rendered</c>. It always runs (it feeds the watchdog), the log line only matters for unattended runs (--startup-log). It uses the page's own JS channel, no extra window message.
/// </summary>
public sealed class UiProbe : ComponentBase
{
    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private StartupLog Log { get; set; } = default!;

    [Inject]
    private WindowHealth Health { get; set; } = default!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        try
        {
            for (var i = 0; i < 60; i++)
            {
                if (await JS.InvokeAsync<bool>("eval", "document.querySelector('#app nav.nav') !== null"))
                {
                    Health.MarkRendered();
                    Log.Write("ui-rendered");
                    return;
                }

                await Task.Delay(500);
            }
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or JSDisconnectedException or TaskCanceledException)
        {
            // the window may be closed while the script runs
            Log.Write("ui-probe-aborted: " + ex.Message);
            return;
        }

        Log.Write("ui-not-rendered");
    }
}
