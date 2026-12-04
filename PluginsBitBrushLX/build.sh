#!/usr/bin/env bash
# Build every PluginsBitBrushLX plugin, collect the loadable DLLs in dist/ and run the smoke test.
set -euo pipefail

cd "$(dirname "$(readlink -f "$0")")"

CONFIGURATION="${CONFIGURATION:-Release}"
DIST="dist"

echo "==> dotnet build ($CONFIGURATION)"
dotnet build PluginsBitBrushLX.slnx -c "$CONFIGURATION" --nologo

echo "==> collecting plugin DLLs into $DIST"
rm -rf "$DIST"
mkdir -p "$DIST"
find src/*/bin/"$CONFIGURATION"/net10.0 -maxdepth 1 -name 'PluginsBitBrushLX.*.dll' -exec cp {} "$DIST"/ \;

echo "==> smoke test"
dotnet tests/Smoke/bin/"$CONFIGURATION"/net10.0/PluginsBitBrushLX.Smoke.dll "$DIST"

echo
echo "Plugins ready in: $(readlink -f "$DIST")"
echo "Install for the current user with:  ./install.sh"
