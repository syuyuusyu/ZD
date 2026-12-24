#!/usr/bin/env bash
set -u

project_dir="$(cd "$(dirname "$0")/.." && pwd)" || exit 1
if ! command -v godot >/dev/null 2>&1; then
    echo "Smoke test failed: godot was not found on PATH." >&2
    exit 1
fi

log_file="$(mktemp "${TMPDIR:-/tmp}/zd-smoke.XXXXXX")" || exit 1
trap 'rm -f "$log_file"' EXIT

failed=0
if ! GODOT_MCP_RUNTIME=0 godot --headless --path "$project_dir" --quit-after 2 >"$log_file" 2>&1; then
    echo "Smoke test failed: Godot exited with an error." >&2
    failed=1
fi
if ! grep -Fxq 'ZD_BOOT_OK' "$log_file"; then
    echo "Smoke test failed: missing ZD_BOOT_OK line." >&2
    failed=1
fi
if grep -Eq '^[[:space:]]*(SCRIPT ERROR|ERROR):' "$log_file"; then
    echo "Smoke test failed: Godot reported an error." >&2
    failed=1
fi
if [ "$failed" -ne 0 ]; then
    cat "$log_file" >&2
    exit 1
fi
echo "Smoke test passed."
