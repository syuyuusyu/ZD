#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export GODOT_MCP_RUNTIME=0
work=$(mktemp -d "${TMPDIR:-/tmp}/zd-replay.XXXXXX")
trap 'rm -f "$work"/*.inputs "$work"/*.sha256 "$work"/*.log; rmdir "$work"' EXIT

run() {
    godot --headless --path . res://tests/ReplayTests.tscn -- "$1" "$work" 2>&1 | tee "$work/$1.log"
    grep -q "^ZD_REPLAY_OK mode=$1 " "$work/$1.log"
    if grep -Eq '^[[:space:]]*(SCRIPT ERROR|ERROR|ZD_REPLAY_FAILED)' "$work/$1.log"; then exit 1; fi
}

run record
run verify
echo ZD_REPLAY_VERIFIED
