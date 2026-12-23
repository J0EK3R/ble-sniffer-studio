#!/bin/sh
# Starts a published headless program (ble-sniffer-studio) with --simulate, waits for /healthz, stops it with SIGTERM and expects exit code 0.
# Usage: smoke-unix-cli.sh CLI_BINARY   (port 8780 must be free)

set -eu

cli="${1:?usage: smoke-unix-cli.sh CLI_BINARY}"
[ -x "$cli" ] || { echo "binary not found or not executable: $cli" >&2; exit 1; }
work=$(mktemp -d)
export XDG_CONFIG_HOME="$work/config" HOME="$work/home"
mkdir -p "$XDG_CONFIG_HOME" "$HOME"
"$cli" --simulate >"$work/output.txt" 2>&1 &
pid=$!
trap 'kill "$pid" 2>/dev/null || true' EXIT
i=0
until curl -fsS -m 2 http://127.0.0.1:8780/healthz >/dev/null 2>&1; do
    i=$((i + 1))
    if [ "$i" -gt 60 ] || ! kill -0 "$pid" 2>/dev/null; then
        echo "FAIL: no healthz" >&2; cat "$work/output.txt" >&2; exit 1
    fi
    sleep 0.5
done
echo "cli is up: healthz ok"
kill -TERM "$pid"
code=0
wait "$pid" || code=$?
[ "$code" = 0 ] || { echo "FAIL: exit code $code" >&2; cat "$work/output.txt" >&2; exit 1; }
echo "cli closed normally"
rm -rf "$work"
