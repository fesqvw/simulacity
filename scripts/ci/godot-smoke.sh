#!/usr/bin/env bash
# Runs the Godot renderer against a simulator and fails on any error it logs, or if no picture comes out.
#
#   GODOT=/path/to/godot scripts/ci/godot-smoke.sh out.png
#
# Uses OpenGL, so it needs only xvfb-run and Mesa (see scripts/godot-screenshot.sh).
set -euo pipefail

[ $# -eq 1 ] || { sed -n '2,7p' "$0" >&2; exit 2; }
output=$(realpath -m "$1")
repo=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

echo 'step 100' > "$work/commands"
rm -f "$output"
status=0
RENDER=gl "$repo/scripts/godot-screenshot.sh" "$output" --commands "$work/commands" > "$work/log" 2>&1 || status=$?
cat "$work/log"

[ $status -eq 0 ] || { echo "The smoke test failed: the renderer exited with $status." >&2; exit 1; }
[ -s "$output" ] || { echo "The smoke test failed: no picture." >&2; exit 1; }
# A layer that throws is only logged, so the exit code doesn't show it.
if grep -E '^(SCRIPT |USER |USER SCRIPT )?ERROR:|Unhandled [Ee]xception' "$work/log" >&2; then
    echo "The smoke test failed: the renderer logged errors." >&2
    exit 1
fi
