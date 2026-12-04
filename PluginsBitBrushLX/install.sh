#!/usr/bin/env bash
# Copy the PluginsBitBrushLX DLLs into BitBrushLX's per-user Effects folder.
set -euo pipefail

cd "$(dirname "$(readlink -f "$0")")"

TARGET="${XDG_DATA_HOME:-$HOME/.local/share}/BitBrushLX/Effects"
mkdir -p "$TARGET"
cp dist/PluginsBitBrushLX.*.dll "$TARGET"/
echo "Installed $(ls dist/PluginsBitBrushLX.*.dll | wc -l) plugins into $TARGET"
echo "Restart BitBrushLX to load them."
