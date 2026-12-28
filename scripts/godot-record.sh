#!/usr/bin/env bash
# Records the Godot renderer's movement of agents, and checks it against the simulator's data.
#
#   GODOT=/path/to/Godot_v4.8-stable_mono_linux.x86_64 scripts/godot-record.sh <folder> [options] [-- renderer args]
#
#   --map <file>     the simulator's starting map (default: scripts/motion-scenario.txt)
#   --run <s> <x>    how long to run, in simulated seconds, and how fast (default: 45 1)
#   --from <s>       real seconds into the run that pictures start (default 0)
#   --to <s>         ...and that the replay stops (default: the end)
#   --even           time the frames as the simulator meant to, so a busy machine doesn't change the result
#   --no-pictures    only the poses and the checks (still needs xvfb-run)
#   -- ...           passed to the renderer, e.g. --view yaw,pitch,distance --target x,y
#
# The run is captured once from the simulator (<folder>/capture.jsonl), then replayed on a clock that
# advances one frame at a time, so slow software rendering doesn't matter. It writes <folder>/poses.csv,
# pictures, motion.mp4 (if ffmpeg is there) and prints the checks of scripts/check-motion.py.
set -euo pipefail

: "${GODOT:?Set GODOT to the Godot 4.8 .NET editor binary}"
[ $# -ge 1 ] || { sed -n '2,18p' "$0" >&2; exit 2; }
folder=$(realpath -m "$1"); shift
repo=$(cd "$(dirname "$0")/.." && pwd)
map=$repo/scripts/motion-scenario.txt seconds=45 speed=1 fps=30 from=0
replay=()
while [ $# -gt 0 ]; do
    case $1 in
        --map) map=$(realpath "$2"); shift 2 ;;
        --run) seconds=$2; speed=$3; shift 3 ;;
        --from) from=$2; shift 2 ;;
        --to) replay+=(--to "$2"); shift 2 ;;
        --even) replay+=(--even); shift ;;
        --no-pictures) replay+=(--no-pictures); shift ;;
        --) shift; break ;;
        *) echo "Unknown option $1" >&2; exit 2 ;;
    esac
done

project=$repo/src/Simulacity.Renderer.Godot
dotnet build "$project" -v quiet -nologo >&2
dotnet build "$repo/src/Simulacity.Simulator" -v quiet -nologo >&2
[ -d "$project/.godot/imported" ] || [ -f "$project/.godot/global_script_class_cache.cfg" ] \
    || "$GODOT" --headless --path "$project" --import >&2

mkdir -p "$folder"
rm -f "$folder"/frame*.png "$folder/capture.jsonl" "$folder/motion.mp4"
work=$(mktemp -d)
simulator= capturer= replayer=
cleanup() {
    exec 3>&- || true
    [ -z "$simulator" ] || kill "$simulator" 2>/dev/null || true
    [ -z "$capturer" ] || kill "$capturer" 2>/dev/null || true
    [ -z "$replayer" ] || pkill -KILL -f -- "--record $folder --fps" || true
    rm -rf "$work"
}
trap cleanup EXIT

export TMPDIR=$work
mkfifo "$work/in"
dotnet "$repo/src/Simulacity.Simulator/bin/Debug/net10.0/Simulacity.Simulator.dll" --map "$map" \
    < "$work/in" > "$work/simulator.log" 2>&1 &
simulator=$!
exec 3> "$work/in"
"$GODOT" --headless --path "$project" -- --capture "$folder/capture.jsonl" > "$work/capture.log" 2>&1 &
capturer=$!
for _ in $(seq 300); do
    grep -q Capturing "$work/capture.log" && break
    sleep 0.1
done
grep -q Capturing "$work/capture.log" || { cat "$work/capture.log" "$work/simulator.log" >&2; exit 1; }
sleep 0.5
printf 'run %s %s\nquit\n' "$seconds" "$speed" >&3
wait "$simulator"; simulator=
wait "$capturer"; capturer=

driver=(--rendering-driver vulkan)
if [ -z "${VK_ICD_FILENAMES:-}" ] && [ -f /opt/lavapipe/lvp_icd.json ]; then
    export VK_ICD_FILENAMES=/opt/lavapipe/lvp_icd.json
fi
xvfb-run -a -s "-screen 0 1920x1080x24" "$GODOT" --path "$project" "${driver[@]}" --audio-driver Dummy \
    --resolution 960x540 -- --replay "$folder/capture.jsonl" --record "$folder" --fps "$fps" --from "$from" \
    "${replay[@]}" "$@" > "$work/replay.log" 2>&1 &
replayer=$!
# Godot has hung on quitting (ReplayRecorder.Finish avoids the known cause). Once everything is written it has
# 30 s to go, and then is stopped.
left=30
while kill -0 "$replayer" 2>/dev/null; do
    sleep 1
    grep -q '^Recorded ' "$work/replay.log" || continue
    left=$((left - 1))
    [ "$left" -gt 0 ] || { echo "Godot hung on quitting; stopping it" >&2; pkill -KILL -f -- "--record $folder --fps" || true; break; }
done
status=0
wait "$replayer" || status=$?
replayer=
cat "$work/replay.log" >&2
grep -q '^Recorded ' "$work/replay.log" || exit "$((status ? status : 1))"

if command -v ffmpeg >/dev/null && [ -f "$folder/frame00000.png" ]; then
    ffmpeg -y -loglevel error -framerate "$fps" -i "$folder/frame%05d.png" -pix_fmt yuv420p "$folder/motion.mp4"
fi
python3 -I "$repo/scripts/check-motion.py" "$folder"
