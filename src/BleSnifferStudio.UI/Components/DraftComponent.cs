// Base class of the components that show or edit the shared settings draft.

using BleSnifferStudio.UI.SettingsPanel;
using Microsoft.AspNetCore.Components;

namespace BleSnifferStudio.UI.Components;

/// <summary>
/// A component bound to the <see cref="SettingsDraft"/>: it renders again after every change of the draft. A child whose
/// parameters did not change is not rendered with its parent, so every such component listens by itself.
/// </summary>
public abstract class DraftComponent : ComponentBase, IDisposable
{
    /// <summary>
    /// The shared edit state of the Settings page.
    /// </summary>
    [Inject]
    protected SettingsDraft Draft { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized() => Draft.Changed += OnDraftChanged;

    /// <inheritdoc />
    public virtual void Dispose()
    {
        Draft.Changed -= OnDraftChanged;
        GC.SuppressFinalize(this);
    }

    private void OnDraftChanged() => _ = InvokeAsync(StateHasChanged);
}
