// Base class of every live page: a timer re-renders the component a few times per second.

using Microsoft.AspNetCore.Components;

namespace BleSnifferStudio.UI.Components;

/// <summary>
/// Component with a refresh loop. The engine never pushes into the UI; components poll the cheap
/// "did anything change" values, so the render rate is bounded no matter how fast frames arrive.
/// </summary>
public abstract class StudioComponent : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _stop = new();

    /// <summary>
    /// The application services.
    /// </summary>
    [Inject]
    protected StudioContext Studio { get; set; } = null!;

    /// <summary>
    /// Refresh period in milliseconds (the UI renders at most this often).
    /// </summary>
    protected virtual int RefreshMs => 250;

    /// <summary>
    /// Called on every tick on the render thread; return true when the view changed and must be rendered.
    /// </summary>
    protected virtual bool Refresh() => true;

    /// <inheritdoc />
    protected override void OnAfterRender(bool firstRender)
    {
        if (firstRender)
        {
            _ = LoopAsync(_stop.Token);
        }
    }

    /// <inheritdoc />
    public virtual void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Studio.RefreshMs ?? RefreshMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await InvokeAsync(() =>
                {
                    if (Refresh())
                    {
                        StateHasChanged();
                    }
                });
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // component removed (the circuit may already be gone when the last tick arrives)
        }
    }
}
