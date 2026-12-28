#!/usr/bin/env bash
# Takes a picture of the Godot renderer showing a simulator's city, on a machine with no screen or GPU.
#
#   GODOT=/path/to/Godot_v4.8-stable_mono_linux.x86_64 scripts/godot-screenshot.sh out.png [options] [-- renderer args]
#
#   --map <file>        the simulator's starting map (default: the starting map)
#   --commands <file>   simulator commands to run after loading, one per line (e.g. 'agent ...', 'run 60 1')
#   -- ...              passed to the renderer: --view yaw,pitch,distance  --target x,y  --delay <s>  --flat  --no-text  --routes
#
# Needs xvfb-run and Mesa. It draws with Vulkan (lavapipe); set RENDER=gl for OpenGL (the Compatibility
# renderer, which looks a little different). Gets the Godot .NET editor from
# https://github.com/godotengine/godot/releases/tag/4.8-stable. Concurrent runs in separate checkouts don't
# clash: each uses its own TMPDIR, which is where the pipe lives.
set -euo pipefail

: "${GODOT:?Set GODOT to the Godot 4.8 .NET editor binary}"
[ $# -ge 1 ] || { sed -n '2,15p' "$0" >&2; exit 2; }
output=$(realpath -m "$1"); shift
map=() commands=
while [ $# -gt 0 ]; do
    case $1 in
        --map) map=(--map "$(realpath "$2")"); shift 2 ;;
        --commands) commands=$(realpath "$2"); shift 2 ;;
        --) shift; break ;;
        *) echo "Unknown option $1" >&2; exit 2 ;;
    esac
done

repo=$(cd "$(dirname "$0")/.." && pwd)
project=$repo/src/Simulacity.Renderer.Godot
dotnet build "$project" -v quiet -nologo >&2
dotnet build "$repo/src/Simulacity.Simulator" -v quiet -nologo >&2
[ -d "$project/.godot/imported" ] || [ -f "$project/.godot/global_script_class_cache.cfg" ] \
    || "$GODOT" --headless --path "$project" --import >&2

work=$(mktemp -d)
simulator=
cleanup() {
    exec 3>&- || true
    [ -z "$simulator" ] || kill "$simulator" 2>/dev/null || true
    rm -rf "$work"
}
trap cleanup EXIT

export TMPDIR=$work
mkfifo "$work/in"
dotnet "$repo/src/Simulacity.Simulator/bin/Debug/net10.0/Simulacity.Simulator.dll" "${map[@]}" \
    < "$work/in" > "$work/simulator.log" 2>&1 &
simulator=$!
exec 3> "$work/in"
[ -z "$commands" ] || cat "$commands" >&3

if [ "${RENDER:-vulkan}" = gl ]; then
    driver=(--rendering-method gl_compatibility --rendering-driver opengl3)
else
    driver=(--rendering-driver vulkan)
    if [ -z "${VK_ICD_FILENAMES:-}" ] && [ -f /opt/lavapipe/lvp_icd.json ]; then
        export VK_ICD_FILENAMES=/opt/lavapipe/lvp_icd.json
    fi
fi

status=0
timeout 180 xvfb-run -a -s "-screen 0 1920x1080x24" "$GODOT" --path "$project" "${driver[@]}" \
    --audio-driver Dummy --resolution 1280x720 -- --screenshot "$output" "$@" >&2 || status=$?
if [ $status -ne 0 ]; then
    echo "The renderer failed ($status). The simulator said:" >&2
    tail -n 20 "$work/simulator.log" >&2
fi
exit $status
