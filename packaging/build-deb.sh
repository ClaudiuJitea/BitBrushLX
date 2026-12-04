#!/usr/bin/env bash
# Build a self-contained Debian/Ubuntu package: artifacts/bitbrushlx_<version>_amd64.deb
# Needs only the .NET 10 SDK and dpkg-deb (preinstalled on Ubuntu). The package bundles the .NET runtime,
# so end users install nothing else; the few system libraries it needs are pulled in by apt automatically.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
VERSION="${VERSION:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props")}"
ARCH="amd64"
RID="linux-x64"
PKG="bitbrushlx"
STAGE="$OUT/deb/${PKG}_${VERSION}_${ARCH}"
DEB="$OUT/${PKG}_${VERSION}_${ARCH}.deb"

echo "Building $PKG $VERSION ($ARCH)"
rm -rf "$STAGE"
mkdir -p "$STAGE/DEBIAN" "$STAGE/opt/$PKG" "$STAGE/usr/bin" \
         "$STAGE/usr/share/applications" "$STAGE/usr/share/icons/hicolor/scalable/apps" \
         "$STAGE/usr/share/mime/packages" "$STAGE/usr/share/doc/$PKG"

dotnet publish "$ROOT/src/BitBrush.App/BitBrush.App.csproj" -c Release -r "$RID" --self-contained true \
  -p:PublishReadyToRun=true -p:DebugType=none -p:Version="$VERSION" -o "$STAGE/opt/$PKG"

# Bundled PluginsBitBrushLX pack (prebuilt DLLs in PluginsBitBrushLX/dist; run PluginsBitBrushLX/build.sh to refresh).
# The app also loads per-user plugins from ~/.local/share/BitBrushLX/Effects; the bundled copy wins when both exist.
mkdir -p "$STAGE/opt/$PKG/Effects" "$STAGE/usr/share/doc/$PKG/plugins"
for dll in "$ROOT"/PluginsBitBrushLX/dist/PluginsBitBrushLX.*.dll; do
  [ -e "$dll" ] && install -m 644 "$dll" "$STAGE/opt/$PKG/Effects/"
done
for doc in LICENSE CREDITS.md README.md BOLTBAIT.md DPY.md; do
  [ -e "$ROOT/PluginsBitBrushLX/$doc" ] && install -m 644 "$ROOT/PluginsBitBrushLX/$doc" "$STAGE/usr/share/doc/$PKG/plugins/"
done

# Optional LTTng tracing hook; it needs liblttng-ust, which desktops don't have and the app never uses.
rm -f "$STAGE/opt/$PKG/libcoreclrtraceptprovider.so"

# Launcher on PATH.
cat > "$STAGE/usr/bin/$PKG" <<'EOF'
#!/bin/sh
exec /opt/bitbrushlx/BitBrush.App "$@"
EOF
chmod 755 "$STAGE/usr/bin/$PKG"

install -m 644 "$ROOT/packaging/bitbrushlx.desktop" "$STAGE/usr/share/applications/$PKG.desktop"
install -m 644 "$ROOT/packaging/bitbrushlx.svg" "$STAGE/usr/share/icons/hicolor/scalable/apps/$PKG.svg"
install -m 644 "$ROOT/packaging/bitbrushlx-mime.xml" "$STAGE/usr/share/mime/packages/$PKG.xml"
install -m 644 "$ROOT/LICENSE" "$STAGE/usr/share/doc/$PKG/copyright"

# Normalise permissions: directories and the main executable 755, everything else 644.
find "$STAGE/opt" -type d -exec chmod 755 {} +
find "$STAGE/opt" -type f -exec chmod 644 {} +
chmod 755 "$STAGE/opt/$PKG/BitBrush.App"

INSTALLED_KB="$(du -sk "$STAGE" --exclude=DEBIAN | cut -f1)"
cat > "$STAGE/DEBIAN/control" <<EOF
Package: $PKG
Version: $VERSION
Section: graphics
Priority: optional
Architecture: $ARCH
Maintainer: ClaudiuJitea <ClaudiuJitea@users.noreply.github.com>
Installed-Size: $INSTALLED_KB
Depends: libc6 (>= 2.31), libgcc-s1, libstdc++6, zlib1g, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1
Recommends: shared-mime-info, libgl1, fonts-inter | fonts-dejavu-core
Homepage: https://github.com/ClaudiuJitea/BitBrushLX
Description: Linux-first raster image editor
 BitBrushLX is a layered raster image editor with selections, painting and
 shape tools, 60+ effects and adjustments with live preview, a deep undo history,
 and support for PNG, JPEG, WebP, GIF, BMP, TIFF, TGA, DDS, ICO and its own
 layered .bblx format.
 .
 The package is self-contained: the .NET runtime is bundled.
EOF

cat > "$STAGE/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q /usr/share/applications || true
command -v update-mime-database >/dev/null 2>&1 && update-mime-database /usr/share/mime || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
exit 0
EOF
cp "$STAGE/DEBIAN/postinst" "$STAGE/DEBIAN/postrm"
chmod 755 "$STAGE/DEBIAN/postinst" "$STAGE/DEBIAN/postrm"

dpkg-deb --root-owner-group -Zxz --build "$STAGE" "$DEB"
echo "Wrote $DEB ($(du -h "$DEB" | cut -f1))"
