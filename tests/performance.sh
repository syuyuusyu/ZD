#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export GODOT_MCP_RUNTIME=0
scene=res://tests/PerformanceTests.tscn
front=front5000,front10000,front20000,front30000
log=$(mktemp "${TMPDIR:-/tmp}/zd-m6.XXXXXX")
trap 'rm -f "$log"' EXIT

run_benchmarks() {
    godot --headless --path . "$scene" -- all 40
    godot --headless --path . "$scene" -- passage 400
    godot --headless --path . "$scene" -- "$front" 120
    godot --headless --path . "$scene" -- heavy10000,vault10000,venom10000,sweep10000 240
    if [[ ${1:-} == --headless ]]; then return 0; fi
    window=(godot --path . --resolution 1152x648 --disable-vsync "$scene" --)
    "${window[@]}" all 40 normal
    "${window[@]}" "$front" 120 normal
    "${window[@]}" heavy10000,vault10000,venom10000,sweep10000 240 normal
    for mode in placeholder animated; do
        "${window[@]}" march10000 40 "$mode"
    done
}

run_benchmarks "$@" 2>&1 | tee "$log"
# Compare the same scenario and duration across builds and rendering modes, never timings.
awk -v headless="${1:-}" '
/^M6 case=/ {
    if (NR == FNR) { expected[$2 " " $3] = $NF; next }
    key = $2 " " $6
    if (!(key in expected) || expected[key] != $NF) {
        print "State mismatch", key, $3, expected[key], $NF
        failed = 1
    }
    rows++
}
/^ZD_M6_OK/ { runs++ }
/^(ERROR|SCRIPT ERROR|ZD_M6_FAILED)/ { failed = 1 }
END {
    if (failed || (headless == "--headless" ? (rows != 26 || runs != 4) : (rows != 53 || runs != 9))) exit 1
    print "ZD_M6_VERIFIED", rows
}' docs/benchmarks/m8-hashes.txt "$log"
