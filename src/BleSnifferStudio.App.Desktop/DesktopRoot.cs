// Root component of the window.

using BleSnifferStudio.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// The shared router of the UI plus the probe that reports the first rendered page to the startup log. Written as a class (not a .razor file) so
/// this project needs no Razor SDK: the static web assets of the WebView package belong to the executable projects.
/// </summary>
public sealed class DesktopRoot : ComponentBase
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<Routes>(0);
        builder.CloseComponent();
        builder.OpenComponent<UiProbe>(1);
        builder.CloseComponent();
    }
}
