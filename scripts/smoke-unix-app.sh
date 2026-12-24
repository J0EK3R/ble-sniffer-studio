#!/bin/sh
# Starts a published Linux / macOS desktop app with --simulate and checks that the window and the web view come up.
#
# Usage: smoke-unix-app.sh APP_BINARY [--xvfb] [--screenshot FILE.png]
#   APP_BINARY          the ble-sniffer-studio-app executable (inside the unpacked tarball or the .app bundle)
#   --xvfb              run it on a private virtual X display (Xvfb :NN); needs the programs Xvfb and, for --screenshot, import (ImageMagick)
#   --content DIR       the folder with wwwroot (default: the folder of APP_BINARY; for the macOS bundle Contents/Resources/app)
#   --screenshot FILE   save a screenshot of the display once the UI is rendered (an artifact for looking at, not a check)
#
# Waits for /healthz and for the startup-log milestones window-shown, webview-initialized and ui-rendered (see StartupLog: ui-rendered
# means the navigation bar of the shared layout is in the page, so a white window cannot pass), then sends SIGTERM and expects exit code 0
# within 20 s. Exit 1 on any failure, with the startup log and the output of the app printed. The settings of the run live in a throw-away
# directory; SMOKE_TIMEOUT (seconds, default 90) limits the wait for the UI; port 8780 (the MCP default) must be free.

set -eu

app=""
xvfb=0
shot=""
content=""
while [ $# -gt 0 ]; do
    case "$1" in
        --xvfb) xvfb=1 ;;
        --screenshot) shift; shot="$1" ;;
        --content) shift; content="$1" ;;
        *) app="$1" ;;
    esac
    shift
done
[ -x "$app" ] || { echo "app binary not found or not executable: $app" >&2; exit 1; }
# the files the window loads (the page script comes from the static web assets of the WebView package)
for file in wwwroot/index.html wwwroot/_framework/blazor.webview.js wwwroot/_framework/blazor.web.js; do
    [ -f "${content:-$(dirname "$app")}/$file" ] || { echo "published app lacks $file" >&2; exit 1; }
done

work=$(mktemp -d)
log="$work/startup.log"
out="$work/output.txt"
mkdir -p "$work/config" "$work/home"
export XDG_CONFIG_HOME="$work/config" HOME="$work/home"
: > "$log"
pids=""

# Prints what the app said and stops everything this script started.
cleanup() {
    for p in $pids; do kill "$p" 2>/dev/null || true; done
}
fail() {
    echo "FAIL: $1" >&2
    echo "---- startup log ----" >&2; cat "$log" >&2 || true
    echo "---- output of the app ----" >&2; cat "$out" >&2 || true
    cleanup
    exit 1
}
trap cleanup EXIT

if [ "$xvfb" = 1 ]; then
    display=":$((90 + $$ % 9))"
    Xvfb "$display" -screen 0 1280x800x24 >"$work/xvfb.txt" 2>&1 &
    pids="$!"
    export DISPLAY="$display"
    unset WAYLAND_DISPLAY
    # a software renderer: the runner has no GPU
    export WEBKIT_DISABLE_COMPOSITING_MODE=1 GDK_BACKEND=x11
    sleep 2
fi

"$app" --simulate --startup-log "$log" >"$out" 2>&1 &
app_pid=$!
pids="$pids $app_pid"

logged() { grep -q "$1" "$log"; }

deadline=$(( $(date +%s) + ${SMOKE_TIMEOUT:-90} ))
healthy=0
while :; do
    kill -0 "$app_pid" 2>/dev/null || fail "app exited early"
    logged "^error:" && fail "app reported a startup error"
    logged "^window-unavailable" && fail "the window could not be created"
    if [ "$healthy" = 0 ] && curl -fsS -m 2 http://127.0.0.1:8780/healthz >/dev/null 2>&1; then healthy=1; fi
    if [ "$healthy" = 1 ] && logged "^ui-rendered"; then break; fi
    [ "$(date +%s)" -lt "$deadline" ] || fail "timeout: healthz=$healthy"
    sleep 0.5
done
for milestone in window-shown webview-initialized ui-rendered; do
    logged "^$milestone" || fail "milestone $milestone missing"
done
echo "app is up: healthz ok, UI rendered"

if [ -n "$shot" ]; then
    # the probe fires as soon as the page is in the DOM; give the web view a moment to paint it before the picture is taken
    sleep 3
    # best effort: a missing tool must not fail the smoke test, the milestones above are the check
    if [ "$xvfb" = 1 ]; then
        import -window root "$shot" || echo "screenshot failed (not a test failure)" >&2
    elif command -v screencapture >/dev/null 2>&1; then
        screencapture -x "$shot" || echo "screenshot failed (not a test failure)" >&2
    fi
fi

kill -TERM "$app_pid"
i=0
while kill -0 "$app_pid" 2>/dev/null; do
    i=$((i + 1))
    [ "$i" -lt 40 ] || fail "app did not end within 20 s after SIGTERM"
    sleep 0.5
done
code=0
wait "$app_pid" || code=$?
[ "$code" = 0 ] || fail "app ended with exit code $code"
echo "app closed normally"
rm -rf "$work"
