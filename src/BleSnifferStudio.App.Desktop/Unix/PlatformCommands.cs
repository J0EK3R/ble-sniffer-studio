// What differs between Linux and macOS in the desktop services: which command line opens a folder, copies text, opens a browser.

using BleSnifferStudio.UI.SettingsPanel;

namespace BleSnifferStudio.App.Desktop.Unix;

/// <summary>
/// One command line: the program, its arguments (never joined into a shell string) and optional text for its standard input.
/// </summary>
/// <param name="File">Program name or absolute path.</param>
/// <param name="Arguments">Arguments, one element each.</param>
/// <param name="Stdin">Text written to the standard input (the clipboard tools read it there), or null.</param>
public sealed record ProcessCall(string File, IReadOnlyList<string> Arguments, string? Stdin = null)
{
    /// <summary>
    /// Equal when program, arguments (element by element) and input are equal.
    /// </summary>
    public bool Equals(ProcessCall? other) =>
        other is not null && File == other.File && Stdin == other.Stdin && Arguments.SequenceEqual(other.Arguments);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(File, Stdin, Arguments.Count);
}

/// <summary>
/// The command lines of one operating system. Pure: nothing is started here, so every line is unit-tested without a desktop.
/// </summary>
public interface IPlatformCommands
{
    /// <summary>
    /// Name for messages ("Linux", "macOS").
    /// </summary>
    string Name { get; }

    /// <summary>
    /// False when a window cannot be shown (Linux without X11 / Wayland session); then the window is not even attempted.
    /// </summary>
    bool HasDisplay { get; }

    /// <summary>
    /// The command that shows a located path in the file manager: a folder is opened; a file is revealed where the system can do that, otherwise
    /// its folder is opened.
    /// </summary>
    /// <param name="target">From <see cref="PathLocator.LocateAsync"/>; must be <see cref="PathTarget.Ok"/>.</param>
    ProcessCall ShowLocation(PathTarget target);

    /// <summary>
    /// The command that copies <paramref name="text"/> to the clipboard, or null when no tool is available.
    /// </summary>
    /// <param name="text">The text.</param>
    ProcessCall? CopyToClipboard(string text);

    /// <summary>
    /// The command that opens an address in the default browser.
    /// </summary>
    /// <param name="url">An http address of the listener.</param>
    ProcessCall OpenUrl(string url);
}
