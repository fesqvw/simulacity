#!/usr/bin/env bash
# Exports the Godot renderer for Linux and checks that the result holds our C#.
#
#   GODOT=/path/to/godot scripts/ci/godot-export-check.sh [out-dir]
#
# Needs the Linux export template (scripts/ci/get-godot.sh gets it). Godot's exit code can't be trusted: without
# a solution file in the project folder it "completes with warnings" and writes a binary with no C# in it
# (docs/research/godot.md). The solution is written here and removed afterwards, because one left there would
# stop 'dotnet build <project folder>' from knowing which file to build.
set -euo pipefail

: "${GODOT:?Set GODOT to the Godot 4.8 .NET editor binary}"
repo=$(cd "$(dirname "$0")/../.." && pwd)
project=$repo/src/Simulacity.Renderer.Godot
name=Simulacity.Renderer.Godot
solution=$project/$name.slnx

work=$(mktemp -d)
made_solution=
cleanup() {
    [ -z "$made_solution" ] || rm -f "$solution"
    rm -rf "$work"
}
trap cleanup EXIT

out=$(realpath -m "${1:-$work/export}")
rm -rf "$out"
mkdir -p "$out"

dotnet build "$project/$name.csproj" -v quiet -nologo
if [ ! -e "$solution" ]; then
    made_solution=1
    printf '<Solution>\n  <Project Path="%s.csproj" />\n</Solution>\n' "$name" > "$solution"
fi

"$GODOT" --headless --path "$project" --import
"$GODOT" --headless --path "$project" --export-release Linux "$out/simulacity.x86_64"

[ -x "$out/simulacity.x86_64" ] || { echo "Export check failed: no executable." >&2; exit 1; }
data=$out/data_${name}_linuxbsd_x86_64
for dll in "$name" Simulacity.Contracts Simulacity.Renderer.Geometry Simulacity.Transport.NamedPipes GodotSharp; do
    [ -f "$data/$dll.dll" ] || { echo "Export check failed: $data/$dll.dll is missing." >&2; exit 1; }
done
if [ -e "$data/Simulacity.Core.dll" ]; then
    echo "Export check failed: the renderer must not ship the simulation (Simulacity.Core)." >&2
    exit 1
fi

# Start the exported build for a few frames, with no simulator, so that a fault in loading the C# shows.
status=0
TMPDIR=$work timeout 60 "$out/simulacity.x86_64" --headless --quit-after 60 > "$work/run.log" 2>&1 || status=$?
cat "$work/run.log"
if [ $status -ne 0 ] || grep -E '^(SCRIPT |USER |USER SCRIPT )?ERROR:|Unhandled [Ee]xception' "$work/run.log" >&2; then
    echo "Export check failed: the exported build didn't start cleanly ($status)." >&2
    exit 1
fi
echo "Export check passed: $out"
