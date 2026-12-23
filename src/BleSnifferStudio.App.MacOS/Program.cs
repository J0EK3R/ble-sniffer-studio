// Entry point of the macOS desktop app (ble-sniffer-studio-app inside the .app bundle): everything is in App.Desktop, this file only names the platform.

using BleSnifferStudio.App.Desktop;
using BleSnifferStudio.App.MacOS;

return DesktopApp.Run(args, new MacCommands());
