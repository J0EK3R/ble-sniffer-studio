// Platform module of the Windows desktop app.

using Autofac;
using BleSnifferStudio.Link;
using BleSnifferStudio.UI;

namespace BleSnifferStudio.App.Windows;

/// <summary>
/// What only the Windows app contributes: serial port discovery through WMI, the "show in Explorer" action and the native clipboard.
/// </summary>
public sealed class WindowsModule : Module
{
    /// <inheritdoc />
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<WindowsPortEnumerator>().As<IPortEnumerator>().SingleInstance();
        builder.RegisterType<ExplorerFileActions>().As<IFileActions>().SingleInstance();
        builder.RegisterType<WpfClipboard>().As<IClipboardService>().SingleInstance();
    }
}
