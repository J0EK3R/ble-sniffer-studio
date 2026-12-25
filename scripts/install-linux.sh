#!/bin/sh
# Installs the headless ble-sniffer-studio as a systemd service (Raspberry Pi OS, Debian, Ubuntu, Fedora ...).
# Run it as root from the unpacked ble-sniffer-studio-cli-linux-* tarball:  sudo ./install-linux.sh [options]
#
# Options:
#   --enable          enable the service and start it now (default: install only)
#   --no-lan          listen on 127.0.0.1 only (default: 0.0.0.0; MCP always needs the access token, the web UI is open unless the login is switched on)
#   --no-automount    do not install the udev rule that mounts the UF2BOOT drive for the service user (desktops mount it themselves)
#   --uninstall       remove what this script installed (the service user and the data directory stay; the script says how to remove them)
#   --prefix DIR      program directory (default /opt/ble-sniffer-studio)
#   --bin-dir DIR     where the "ble-sniffer-studio" link goes (default /usr/local/bin)
#   --dest-root DIR   install into DIR instead of / and touch no user, service or udev state (for tests)
#   -h, --help        this text

set -eu

prefix=/opt/ble-sniffer-studio
service_user=ble-sniffer # the user of the service; also owns the UF2BOOT mount
bindir=/usr/local/bin
dest=""
enable=0
lan=1
automount=1
uninstall=0
here=$(cd "$(dirname "$0")" && pwd)

usage() { sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; }
die() { echo "install-linux.sh: $1" >&2; exit 1; }

while [ $# -gt 0 ]; do
    case "$1" in
        --enable) enable=1 ;;
        --no-lan) lan=0 ;;
        --no-automount) automount=0 ;;
        --uninstall) uninstall=1 ;;
        --prefix) shift; prefix="${1:?--prefix needs a directory}" ;;
        --bin-dir) shift; bindir="${1:?--bin-dir needs a directory}" ;;
        --dest-root) shift; dest="${1:?--dest-root needs a directory}" ;;
        -h|--help) usage; exit 0 ;;
        *) die "unknown option $1 (see --help)" ;;
    esac
    shift
done

unit_path="$dest/etc/systemd/system/ble-sniffer-studio.service"
rules_path="$dest/etc/udev/rules.d/99-ble-sniffer.rules"
automount_path="$dest/etc/udev/rules.d/99-uf2boot-automount.rules"
automount_marker="# ble-sniffer-studio automount"
link_path="$dest$bindir/ble-sniffer-studio"
prefix_path="$dest$prefix"
real=1
[ -n "$dest" ] && real=0
[ "$real" = 0 ] || [ "$(id -u)" = 0 ] || die "run as root (sudo ./install-linux.sh)"

# True when the path is a symbolic link to this installation's program (the only thing at that path that this script may replace or remove).
is_our_link() {
    [ -L "$1" ] && [ "$(readlink "$1")" = "$prefix/ble-sniffer-studio" ]
}

# True when the file is an automount rule of this installer (its first line is the marker; a foreign rule of that name stays).
is_our_automount() {
    [ -f "$1" ] && [ "$(head -n 1 "$1")" = "$automount_marker" ]
}

# Runs a system command; with --dest-root it is only printed.
system() {
    if [ "$real" = 1 ]; then "$@"; else echo "(dest-root) would run: $*"; fi
}

if [ "$uninstall" = 1 ]; then
    if [ "$real" = 1 ] && command -v systemctl >/dev/null 2>&1; then
        systemctl disable --now ble-sniffer-studio 2>/dev/null || true
    fi
    rm -f "$unit_path" "$rules_path"
    if is_our_automount "$automount_path"; then
        rm -f "$automount_path"
    elif [ -e "$automount_path" ]; then
        echo "Left $automount_path alone: it was not installed by this script." >&2
    fi
    if is_our_link "$link_path"; then
        rm -f "$link_path"
    elif [ -e "$link_path" ] || [ -L "$link_path" ]; then
        echo "Left $link_path alone: it is not a link to $prefix/ble-sniffer-studio." >&2
    fi
    # only the program directory this script created
    [ -f "$prefix_path/.installed-by-install-linux" ] && rm -rf "$prefix_path"
    if [ "$real" = 1 ]; then
        command -v systemctl >/dev/null 2>&1 && systemctl daemon-reload
        command -v udevadm >/dev/null 2>&1 && udevadm control --reload
    fi
    echo "Removed the program, the link, the unit and the udev rules."
    echo "Kept: the user ble-sniffer and /var/lib/ble-sniffer-studio (token, settings). To remove them: sudo userdel ble-sniffer; sudo rm -r /var/lib/ble-sniffer-studio"
    exit 0
fi

[ -x "$here/ble-sniffer-studio" ] || die "ble-sniffer-studio not found next to this script: run it from the unpacked tarball"
[ "$automount" = 0 ] || [ -f "$here/packaging/99-uf2boot-automount.rules" ] || die "packaging/99-uf2boot-automount.rules not found next to this script"
[ -f "$here/packaging/ble-sniffer-studio.service" ] || die "packaging/ble-sniffer-studio.service not found next to this script"

# program files. An update replaces the program directory completely, so files of the old version do not stay; that is only done in a
# directory that carries this script's marker (data and settings live in /var/lib/ble-sniffer-studio, never here).
if [ -d "$prefix_path" ] && [ ! -f "$prefix_path/.installed-by-install-linux" ] && [ -n "$(ls -A "$prefix_path")" ]; then
    die "$prefix exists and was not created by this script; choose another --prefix or remove it"
fi
if [ -f "$prefix_path/.installed-by-install-linux" ]; then
    find "$prefix_path" -mindepth 1 -delete
fi
mkdir -p "$prefix_path" "$dest$bindir" "$(dirname "$unit_path")" "$(dirname "$rules_path")"
# --no-same-owner: the files belong to the installing user (root), not to the uid that built the tarball
(cd "$here" && tar -cf - --exclude=./install-linux.sh --exclude=./packaging --exclude='./README*' --exclude='./LICENSE*' --exclude='./THIRD-PARTY*' .) | tar -xf - --no-same-owner -C "$prefix_path"
cp "$here"/LICENSE* "$here"/THIRD-PARTY* "$prefix_path/" 2>/dev/null || true
: > "$prefix_path/.installed-by-install-linux"
if [ ! -e "$link_path" ] && [ ! -L "$link_path" ] || is_our_link "$link_path"; then
    ln -sfn "$prefix/ble-sniffer-studio" "$link_path"
else
    echo "Warning: $link_path exists and is not a link to $prefix/ble-sniffer-studio: left alone. Start the program as $prefix/ble-sniffer-studio." >&2
fi

# service user: no login, member of dialout (serial ports)
if [ "$real" = 1 ]; then
    getent group dialout >/dev/null || die "the group dialout does not exist (Arch: uucp); edit SupplementaryGroups and the udev rule first"
    id "$service_user" >/dev/null 2>&1 || useradd --system --user-group --home-dir /var/lib/ble-sniffer-studio --no-create-home --shell /usr/sbin/nologin "$service_user"
else
    echo "(dest-root) would create the system user ble-sniffer in the group dialout"
fi

# unit: the program path follows --prefix, --no-lan keeps the listener on loopback
host=0.0.0.0
[ "$lan" = 1 ] || host=127.0.0.1
sed -e "s|^ExecStart=.*|ExecStart=$prefix/ble-sniffer-studio --mcp-host $host|" "$here/packaging/ble-sniffer-studio.service" > "$unit_path"
cp "$here/packaging/99-ble-sniffer.rules" "$rules_path"
# automount rule for the firmware update: the service user owns the mounted UF2BOOT drive. A foreign file of that name is not overwritten.
if [ "$automount" = 1 ]; then
    if [ ! -e "$automount_path" ] || is_our_automount "$automount_path"; then
        sed -e "s|@USER@|$service_user|g" -e "s|@GROUP@|$service_user|g" "$here/packaging/99-uf2boot-automount.rules" > "$automount_path"
        [ -x /usr/bin/systemd-mount ] || [ "$real" = 0 ] || echo "Note: /usr/bin/systemd-mount was not found (the rule uses this path); the UF2BOOT automount rule does nothing until it is installed (systemd package)." >&2
    else
        echo "Warning: $automount_path exists and was not installed by this script: left alone (the UF2BOOT drive may not be mounted)." >&2
    fi
fi
system systemctl daemon-reload
system udevadm control --reload
system udevadm trigger --subsystem-match=tty

if [ "$enable" = 1 ]; then
    system systemctl enable --now ble-sniffer-studio
else
    system systemctl try-restart ble-sniffer-studio # an update restarts the service only if it was running
fi

echo "Installed $("$prefix_path/ble-sniffer-studio" --version 2>/dev/null || echo ble-sniffer-studio) to $prefix."
if [ "$lan" = 1 ]; then
    echo "Network: the service listens on ALL interfaces (0.0.0.0:8780, plain HTTP; MCP needs the access token, the web UI is open without a login by default: anyone on the LAN can use it). Reinstall with --no-lan to keep it on this machine."
    echo "         If ufw is active: sudo ufw allow 8780/tcp   (only for a trusted LAN)"
else
    echo "Network: the service listens on 127.0.0.1 only (use an SSH tunnel or reinstall without --no-lan)."
fi
[ "$enable" = 1 ] || echo "Start:   sudo systemctl enable --now ble-sniffer-studio"
echo "Token:   sudo -u ble-sniffer XDG_CONFIG_HOME=/var/lib ble-sniffer-studio --show-token"
echo "Web UI:  open http://<this-host>:8780/ (no login by default; Settings > Access > Token switches the login on, then:"
echo "         journalctl -u ble-sniffer-studio | grep 'log in'   prints a one-time browser link, valid 60 minutes)"
echo "Docs:    docs/raspberry-pi.md (README-raspberry-pi.md in the tarball)"
