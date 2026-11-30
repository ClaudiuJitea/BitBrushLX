#!/usr/bin/env bash
# Build a self-contained Linux AppImage. Requires dotnet 10 and appimagetool on PATH.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
APPDIR="$OUT/BitBrushLX.AppDir"
rm -rf "$APPDIR"
mkdir -p "$APPDIR/usr/bin" "$APPDIR/usr/share/applications" "$APPDIR/usr/share/icons/hicolor/scalable/apps"
dotnet publish "$ROOT/src/BitBrush.App/BitBrush.App.csproj" -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=false -o "$APPDIR/usr/bin"
cp "$ROOT/packaging/bitbrushlx.desktop" "$APPDIR/usr/share/applications/"
cp "$ROOT/packaging/bitbrushlx.svg" "$APPDIR/usr/share/icons/hicolor/scalable/apps/"
cp "$ROOT/packaging/bitbrushlx.desktop" "$APPDIR/"
cp "$ROOT/packaging/bitbrushlx.svg" "$APPDIR/"
cat > "$APPDIR/AppRun" <<'APPRUN'
#!/bin/sh
HERE="$(dirname "$(readlink -f "$0")")"
exec "$HERE/usr/bin/BitBrush.App" "$@"
APPRUN
chmod +x "$APPDIR/AppRun"
appimagetool "$APPDIR" "$OUT/BitBrushLX-x86_64.AppImage"
