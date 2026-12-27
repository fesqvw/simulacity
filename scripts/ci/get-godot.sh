#!/usr/bin/env bash
# Gets the Godot .NET editor and the Linux release export template for CI, and prints the editor's path.
#
#   scripts/ci/get-godot.sh <dir>
#
# The editor goes into <dir>/editor and the template into <dir>/data/godot/export_templates, so set
# XDG_DATA_HOME=<dir>/data when exporting. What's already there is kept, so <dir> can be cached. Downloads are
# checked against the SHA-256 sums below: change them with the version.
set -euo pipefail

[ $# -eq 1 ] || { sed -n '2,9p' "$0" >&2; exit 2; }
mkdir -p "$1"
dir=$(cd "$1" && pwd)

version=4.8-stable
release=https://github.com/godotengine/godot/releases/download/$version
editor_name=Godot_v${version}_mono_linux_x86_64
editor=$dir/editor/$editor_name/Godot_v${version}_mono_linux.x86_64
editor_sum=f470bda737ca82c46049b8a94886f56242652b3d65e3dae40606a34a53d60324
templates=$dir/data/godot/export_templates/4.8.stable.mono
templates_sum=f2c760514f465d963bd50a213e3f13c8eac1dd225cd2ed1985f854e80ff79cfd

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

fetch() { # <file> <sha256>
    curl -sSfL --retry 3 -o "$work/$1" "$release/$1"
    echo "$2  $work/$1" | sha256sum -c --quiet - >&2
}

if [ ! -x "$editor" ]; then
    fetch "$editor_name.zip" "$editor_sum"
    unzip -q -o "$work/$editor_name.zip" -d "$dir/editor"
    rm "$work/$editor_name.zip"
fi

# The templates are one 1.1 GB archive for every platform; only one file of it is kept.
if [ ! -f "$templates/linux_release.x86_64" ]; then
    archive=Godot_v${version}_mono_export_templates.tpz
    fetch "$archive" "$templates_sum"
    mkdir -p "$templates"
    unzip -q -o -j "$work/$archive" templates/version.txt templates/linux_release.x86_64 -d "$templates"
fi

echo "$editor"
