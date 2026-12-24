// Autofac module with what the Linux and macOS desktop apps add to the application host.

using Autofac;
using BleSnifferStudio.App.Desktop.Unix;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.App.Desktop;

/// <summary>
/// The file manager / dialog actions and the clipboard of the desktop window, built on the command lines of the platform. The serial port
/// enumeration needs no module: the default one of the core already knows Linux (sysfs) and macOS (ioreg).
/// </summary>
/// <param name="commands">The command lines of this operating system.</param>
/// <param name="runner">Starts them.</param>
/// <param name="dialogs">Connects the choose dialogs to the window once it exists.</param>
public sealed class DesktopPlatformModule(IPlatformCommands commands, IProcessRunner runner, WindowDialogs dialogs) : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterInstance(new UnixFileActions(commands, runner, dialogs)).As<IFileActions>().ExternallyOwned();
        builder.RegisterInstance(new UnixClipboard(commands, runner)).As<IClipboardService>().ExternallyOwned();
    }
}
