ble-sniffer-studio, Linux desktop app
=====================================

Start:  ./ble-sniffer-studio-app            (add --simulate to try it without a dongle)

The window needs GTK 3 and WebKitGTK 4.1 from the system (Ubuntu 22.04+, Debian 12+, Raspberry Pi OS Bookworm):

  Debian / Ubuntu / Raspberry Pi OS:  sudo apt install libgtk-3-0 libwebkit2gtk-4.1-0 libnotify4
  Fedora:                             sudo dnf install gtk3 webkit2gtk4.1 libnotify
  Arch:                               sudo pacman -S gtk3 webkit2gtk-4.1 libnotify

Without them (or without a graphical session) the app says so and, with a display, opens the web UI in your browser instead.
For a Raspberry Pi without a screen use the headless package ble-sniffer-studio-cli-linux-arm64 (systemd service).

Serial access:  the dongle needs your user in the group dialout (sudo usermod -aG dialout $USER, then log in again) or the udev rule
from the headless package.  Blank window on a virtual machine: start with WEBKIT_DISABLE_COMPOSITING_MODE=1.

Blank window on Ubuntu 24.04 (AppArmor restricts user namespaces, the web view sandbox cannot start): see docs/linux.md, section "Blank window".

Menu entry (optional): copy ble-sniffer-studio.desktop to ~/.local/share/applications/ and set Exec= to the full path of ble-sniffer-studio-app.
Documentation: https://github.com/J0EK3R/ble-sniffer-studio/blob/main/docs/linux.md
