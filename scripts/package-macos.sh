#!/bin/sh
# Publishes the macOS desktop app and the headless program and packs them (run on macOS: needs sips, iconutil, codesign, ditto).
#
# Usage: package-macos.sh RID [OUTDIR]     RID = osx-arm64 or osx-x64, OUTDIR defaults to artifacts
# Produces below OUTDIR (the program is the bundle executable; licence files are in Contents/Resources):
#   ble-sniffer-studio-app-RID.zip    ble-sniffer-studio.app (self-contained, ad-hoc signed, NOT notarised)
#   ble-sniffer-studio-cli-RID.tar.gz headless program (ad-hoc signed)
# The icon comes from assets/icon/icon-256.png (the 256 px frame of icon.ico, upscaled for the 512 px sizes).
# Ad-hoc signing ("-") gives every binary a valid signature without a developer account: Apple silicon refuses unsigned code, but Gatekeeper
# still asks for an unsigned-by-Apple download once (see docs/macos.md).

set -eu

rid="${1:?usage: package-macos.sh osx-arm64|osx-x64 [OUTDIR]}"
out="${2:-artifacts}"
case "$rid" in osx-arm64|osx-x64) ;; *) echo "unknown runtime identifier: $rid" >&2; exit 1 ;; esac
root=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$out"
out=$(cd "$out" && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

# Signs one file ad hoc, without a timestamp server. Hosted runners sometimes report "timestamps differ ... check your system clock" for a
# single file; the second attempt works, so a failure is only reported after three tries.
sign_file() {
    for attempt in 1 2 3; do
        codesign --force --sign - --timestamp=none "$1" && return 0
        echo "codesign of $1 failed (attempt $attempt)" >&2
        sleep 3
    done
    return 1
}

# Signs a bundle ad hoc with --deep (same retry as sign_file).
sign_file_deep() {
    for attempt in 1 2 3; do
        codesign --force --deep --sign - --timestamp=none "$1" && return 0
        echo "codesign --deep of $1 failed (attempt $attempt)" >&2
        sleep 3
    done
    return 1
}

# Signs every Mach-O file below a directory (libraries and executables).
sign_tree() {
    find "$1" -type f | while read -r file; do
        case "$(file -b "$file")" in
            *Mach-O*) sign_file "$file" ;;
        esac
    done
}

# --- the app bundle ---------------------------------------------------------------------------------------------
app="$stage/ble-sniffer-studio.app"
# The program itself is the bundle executable (Contents/MacOS/ble-sniffer-studio-app), so the Dock and the menu bar show the app's own icon and
# name; a launcher script that execs a program outside Contents/MacOS made macOS treat it as a plain command line tool.
content="$app/Contents/MacOS"
mkdir -p "$content" "$app/Contents/Resources"
dotnet publish "$root/src/BleSnifferStudio.App.MacOS" -c Release -r "$rid" --self-contained -o "$content"
for file in ble-sniffer-studio-app wwwroot/index.html wwwroot/_framework/blazor.web.js wwwroot/_framework/blazor.webview.js; do
    [ -e "$content/$file" ] || { echo "published app lacks $file" >&2; exit 1; }
done
cp "$root/LICENSE" "$root/packaging/THIRD-PARTY-NOTICES.txt" "$root/packaging/LICENSE-Apache-2.0.txt" "$app/Contents/Resources/"
cp "$root/packaging/macos/Info.plist" "$app/Contents/Info.plist"

# icon: an iconset from the 256 px drawing
iconset="$stage/ble-sniffer-studio.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$root/assets/icon/icon-256.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" "$root/assets/icon/icon-256.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/ble-sniffer-studio.icns"

sign_tree "$content"
# Every managed .dll in Contents/MacOS is "code" for codesign. First try the bundle with --deep; if codesign still complains about unsigned
# subcomponents, sign every single file and try again. Which way worked is printed.
if sign_file_deep "$app"; then
    echo "bundle signed with --deep"
else
    echo "--deep was not enough: signing every file of the bundle" >&2
    find "$app/Contents" -type f | while read -r file; do sign_file "$file"; done
    sign_file "$app"
fi
codesign --verify --deep --strict "$app"
ditto -c -k --keepParent "$app" "$out/ble-sniffer-studio-app-$rid.zip"
echo "wrote $out/ble-sniffer-studio-app-$rid.zip"

# --- the headless program ---------------------------------------------------------------------------------------
cli="$stage/cli"
dotnet publish "$root/src/BleSnifferStudio.Cli" -c Release -r "$rid" --self-contained -o "$cli"
[ -e "$cli/ble-sniffer-studio" ] || { echo "published program lacks ble-sniffer-studio" >&2; exit 1; }
cp "$root/LICENSE" "$root/packaging/THIRD-PARTY-NOTICES.txt" "$root/packaging/LICENSE-Apache-2.0.txt" "$cli/"
sign_tree "$cli"
tar -C "$cli" -czf "$out/ble-sniffer-studio-cli-$rid.tar.gz" .
echo "wrote $out/ble-sniffer-studio-cli-$rid.tar.gz"
