#!/usr/bin/env bash
# Refresh lib/ with the host contract assemblies from a local BitBrushLX checkout (Release build).
# Only the built assemblies are copied; the BitBrushLX checkout is not modified.
set -euo pipefail

cd "$(dirname "$(readlink -f "$0")")"

BITBRUSH="${1:?usage: ./sync-lib.sh /path/to/BitBrushLX}"

for project in BitBrush.Core BitBrush.Imaging BitBrush.IO BitBrush.Plugins.Abstractions; do
    src="$BITBRUSH/src/$project/bin/Release/net10.0/$project.dll"
    if [[ ! -f "$src" ]]; then
        echo "missing $src" >&2
        echo "build BitBrushLX in Release first: dotnet build -c Release $BITBRUSH/BitBrushLX.slnx" >&2
        exit 1
    fi
    cp "$src" "lib/$project.dll"
    echo "synced $project.dll"
done
