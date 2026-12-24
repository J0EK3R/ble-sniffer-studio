// Command lines of a Linux desktop: xdg-open for folders and the browser, wl-copy / xclip / xsel for the clipboard.

using System.Collections;
using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.UI.SettingsPanel;

namespace BleSnifferStudio.App.Linux;

/// <summary>
/// The Linux command lines. A file cannot be selected in "the" file manager portably, so a file opens its folder.
/// </summary>
/// <param name="env">Environment variables (DISPLAY, WAYLAND_DISPLAY, PATH).</param>
/// <param name="finder">Looks programs up on the PATH.</param>
public sealed class LinuxCommands(IReadOnlyDictionary<string, string> env, ExecutableFinder finder) : IPlatformCommands
{
    /// <summary>
    /// The commands of the running session (real environment, real file system).
    /// </summary>
    public static LinuxCommands ForCurrentSession() =>
        new(Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? ""), ExecutableFinder.FileSystem);

    /// <inheritdoc />
    public string Name => "Linux";

    /// <inheritdoc />
    public bool HasDisplay => Has("DISPLAY") || Has("WAYLAND_DISPLAY");

    /// <inheritdoc />
    public ProcessCall ShowLocation(PathTarget target) =>
        new("xdg-open", [target.Kind == PathKind.Directory ? target.Path : ParentOf(target.Path)]);

    // The folder of a file path ("/" for a file in the root); string based so that it means the same on every host.
    private static string ParentOf(string path) => path.LastIndexOf('/') is var i and > 0 ? path[..i] : "/";

    /// <inheritdoc />
    public ProcessCall? CopyToClipboard(string text)
    {
        // a Wayland session prefers wl-copy; xclip and xsel also work through XWayland and in X11 sessions
        var xclip = ("xclip", (IReadOnlyList<string>)["-selection", "clipboard"]);
        var xsel = ("xsel", (IReadOnlyList<string>)["--clipboard", "--input"]);
        var candidates = Has("WAYLAND_DISPLAY") ? [("wl-copy", (IReadOnlyList<string>)[]), xclip, xsel] : new[] { xclip, xsel };
        foreach (var (tool, arguments) in candidates)
        {
            if (finder.Find(tool, env.GetValueOrDefault("PATH")) is { } path)
            {
                return new ProcessCall(path, arguments, text);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public ProcessCall OpenUrl(string url) => new("xdg-open", [url]);

    private bool Has(string variable) => env.TryGetValue(variable, out var value) && value.Length > 0;
}
