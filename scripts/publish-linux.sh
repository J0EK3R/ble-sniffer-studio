#!/bin/sh
# Publishes the Linux desktop app and the headless program for one CPU architecture as tarballs.
#
# Usage: publish-linux.sh ARCH [OUTDIR]     ARCH = x64 or arm64, OUTDIR defaults to artifacts
# Produces below OUTDIR:
#   ble-sniffer-studio-app-linux-ARCH.tar.gz   desktop window (self-contained; needs GTK 3 and WebKitGTK 4.1 from the system, see README-linux.txt)
#   ble-sniffer-studio-cli-linux-ARCH.tar.gz   headless program + install script, systemd unit and udev rule (self-contained)
# Publish on a machine of the same architecture (or accept that the native window library is only checked at run time).

set -eu

arch="${1:?usage: publish-linux.sh x64|arm64 [OUTDIR]}"
out="${2:-artifacts}"
case "$arch" in x64|arm64) ;; *) echo "unknown architecture: $arch" >&2; exit 1 ;; esac
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$out"
out=$(cd "$out" && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

# the app: window executable, shared UI, native Photino library for this architecture
dotnet publish "$root/src/BleSnifferStudio.App.Linux" -c Release -r "linux-$arch" --self-contained -o "$stage/app"
for file in wwwroot/index.html wwwroot/_framework/blazor.web.js wwwroot/_framework/blazor.webview.js ble-sniffer-studio-app app-icon.png; do
    [ -e "$stage/app/$file" ] || { echo "published app lacks $file" >&2; exit 1; }
done
cp "$root/LICENSE" "$root/packaging/THIRD-PARTY-NOTICES.txt" "$root/packaging/LICENSE-Apache-2.0.txt" "$stage/app/"
cp "$root/packaging/linux/README-linux.txt" "$root/packaging/linux/ble-sniffer-studio.desktop" "$stage/app/"
tar -C "$stage/app" -czf "$out/ble-sniffer-studio-app-linux-$arch.tar.gz" .
echo "wrote $out/ble-sniffer-studio-app-linux-$arch.tar.gz"

# the headless program with the Raspberry Pi / server files
dotnet publish "$root/src/BleSnifferStudio.Cli" -c Release -r "linux-$arch" --self-contained -o "$stage/cli"
for file in ble-sniffer-studio wwwroot/_framework/blazor.web.js; do
    [ -e "$stage/cli/$file" ] || { echo "published program lacks $file" >&2; exit 1; }
done
mkdir -p "$stage/cli/packaging"
cp "$root/LICENSE" "$root/packaging/THIRD-PARTY-NOTICES.txt" "$root/packaging/LICENSE-Apache-2.0.txt" "$stage/cli/"
cp "$root/scripts/install-linux.sh" "$stage/cli/install-linux.sh"
cp "$root/packaging/linux/ble-sniffer-studio.service" "$root/packaging/linux/99-ble-sniffer.rules" "$root/packaging/linux/99-uf2boot-automount.rules" "$stage/cli/packaging/"
cp "$root/docs/raspberry-pi.md" "$stage/cli/README-raspberry-pi.md"
tar -C "$stage/cli" -czf "$out/ble-sniffer-studio-cli-linux-$arch.tar.gz" .
echo "wrote $out/ble-sniffer-studio-cli-linux-$arch.tar.gz"
