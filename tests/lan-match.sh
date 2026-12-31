#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")/.."
export GODOT_MCP_RUNTIME=0
logs=$(mktemp -d "${TMPDIR:-/tmp}/zd-lan-match.XXXXXX")
host_pid=""
cleanup() {
    if [[ -n "$host_pid" ]]; then
        kill "$host_pid" 2>/dev/null || true
        wait "$host_pid" 2>/dev/null || true
    fi
    cat "$logs"/host "$logs"/client
    rm -f "$logs"/host "$logs"/client
    rmdir "$logs"
}
trap cleanup EXIT
trap 'exit 1' INT TERM
touch "$logs"/host "$logs"/client
runner=(godot --headless --path . res://tests/LanMatch.tscn --)
"${runner[@]}" host "$@" >"$logs"/host 2>&1 &
host_pid=$!
port=""
for ((i=0; i<200; i++)); do
    port=$(awk '/^ZD_LAN_READY [0-9]+$/ {print $2; exit}' "$logs"/host)
    [[ -n "$port" ]] && break
    kill -0 "$host_pid" 2>/dev/null || break
    sleep 0.1
done
[[ -n "$port" ]] || { echo "Host failed to open a LAN session" >&2; exit 1; }
"${runner[@]}" client "$port" "$@" >"$logs"/client 2>&1 &
client_pid=$!
wait "$client_pid"
wait "$host_pid"
host_pid=""
if [[ " $* " == *" --random "* ]]; then
    grep -Eq '^ZD_LAN_RANDOM tick=120 ' "$logs"/host
else
    grep -Eq '^ZD_LAN_WAVE 5 ' "$logs"/host
fi
grep -Eq '^ZD_LAN_RESULT role=host ' "$logs"/host
grep -Eq '^ZD_LAN_RESULT role=client ' "$logs"/client
if grep -Eq '^[[:space:]]*(SCRIPT ERROR|ERROR|ZD_LAN_MATCH_FAILED):' "$logs"/{host,client}; then
    exit 1
fi
host_hash=$(sed -n 's/^ZD_LAN_RESULT role=host hash=\([[:xdigit:]]*\) .*/\1/p' "$logs"/host)
client_hash=$(sed -n 's/^ZD_LAN_RESULT role=client hash=\([[:xdigit:]]*\) .*/\1/p' "$logs"/client)
[[ -n "$host_hash" && "$host_hash" == "$client_hash" ]] || {
    echo "Final snapshots differ: host=$host_hash client=$client_hash" >&2
    exit 1
}
[[ "$(awk '/^ZD_LAN_RESULT / {print $4}' "$logs/host")" == "$(awk '/^ZD_LAN_RESULT / {print $4}' "$logs/client")" ]] || {
    echo "Intermediate snapshots differ" >&2
    exit 1
}
echo "ZD_LAN_MATCH_OK snapshot=$host_hash"
