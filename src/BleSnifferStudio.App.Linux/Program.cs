// Entry point of the Linux desktop app (ble-sniffer-studio-app): everything is in App.Desktop, this file only names the platform.

using BleSnifferStudio.App.Desktop;
using BleSnifferStudio.App.Linux;

return DesktopApp.Run(args, LinuxCommands.ForCurrentSession());
