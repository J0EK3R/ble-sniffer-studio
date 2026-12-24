// Command lines of macOS: open, open -R and pbcopy (all in /usr/bin).

using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.UI.SettingsPanel;

namespace BleSnifferStudio.App.MacOS;

/// <summary>
/// The macOS command lines; fixed absolute paths, so a changed PATH cannot redirect them.
/// </summary>
public sealed class MacCommands : IPlatformCommands
{
    /// <inheritdoc />
    public string Name => "macOS";

    /// <inheritdoc />
    public bool HasDisplay => true; // a Mac app always runs in a window session

    /// <inheritdoc />
    public ProcessCall ShowLocation(PathTarget target) =>
        target.Kind == PathKind.File ? new("/usr/bin/open", ["-R", target.Path]) : new("/usr/bin/open", [target.Path]);

    /// <inheritdoc />
    public ProcessCall? CopyToClipboard(string text) => new("/usr/bin/pbcopy", [], text);

    /// <inheritdoc />
    public ProcessCall OpenUrl(string url) => new("/usr/bin/open", [url]);
}
