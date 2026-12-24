#!/bin/sh
# Main executable of ble-sniffer-studio.app: starts the real program, which lives (with all its libraries and the web files) in Contents/Resources/app.
# Why: codesign treats every file in Contents/MacOS as code that needs its own signature, including the managed .dll files; in Resources they are
# sealed as data and only the native libraries have to be signed. exec keeps the process id, so the app is the same process for the Dock and for signals.
here=$(cd "$(dirname "$0")" && pwd)
exec "$here/../Resources/app/ble-sniffer-studio-app" "$@"
