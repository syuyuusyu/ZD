#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")/.."
export GODOT_MCP_RUNTIME=0
logs=$(mktemp -d "${TMPDIR:-/tmp}/zd-loopback.XXXXXX")
server=""
cleanup() {
    if [[ -n "$server" ]]; then
        kill "$server" 2>/dev/null || true
        wait "$server" 2>/dev/null || true
    fi
    cat "$logs"/server "$logs"/client
    rm -f "$logs"/server "$logs"/client
    rmdir "$logs"
}
trap cleanup EXIT
trap 'exit 1' INT TERM
touch "$logs/client"
runner=(godot --headless --path . res://tests/Loopback.tscn --)
"${runner[@]}" server >"$logs/server" 2>&1 &
server=$!
port=""
for ((i=0; i<100; i++)); do
    port=$(awk '/^ZD_LISTEN [0-9]+$/ {print $2; exit}' "$logs/server")
    [[ -n "$port" ]] && break
    kill -0 "$server" 2>/dev/null || break
    sleep 0.1
done
[[ -n "$port" ]] || { echo "Server failed to start" >&2; exit 1; }
"${runner[@]}" client "$port" >"$logs/client" 2>&1
wait "$server"
server=""
grep -Fxq 'ZD_LOOPBACK_OK' "$logs/client"
if grep -Eq '^[[:space:]]*(SCRIPT ERROR|ERROR|ZD_LOOPBACK_FAILED):' "$logs"/{server,client}; then
    exit 1
fi
