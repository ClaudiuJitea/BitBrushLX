# Packaging

## Self-contained publish

```bash
dotnet publish src/BitBrush.App/BitBrush.App.csproj -c Release -r linux-x64 --self-contained true \
  -o artifacts/linux-x64
./artifacts/linux-x64/BitBrush.App
```

## Desktop integration

Install `bitbrushlx.desktop` to `~/.local/share/applications/` and `bitbrushlx.svg` to
`~/.local/share/icons/hicolor/scalable/apps/`. The desktop file associates `.bblx` and common image MIME
types. Portable mode: place an empty `BitBrushLX.portable` file next to the executable; settings go to
`<exe>/config` and cache to `<exe>/cache`.

## Debian / Ubuntu package (.deb)

`./packaging/build-deb.sh` (needs only the .NET 10 SDK and `dpkg-deb`). Output:
`artifacts/bitbrushlx_<version>_amd64.deb`. The version comes from `Directory.Build.props` (override with
`VERSION=0.2.0 ./packaging/build-deb.sh`).

The package is self-contained (the .NET runtime is bundled) and installs the app to `/opt/bitbrushlx`, a
`bitbrushlx` launcher in `/usr/bin`, the menu entry, the icon and the `.bblx` MIME type. Runtime system
libraries are declared as `Depends`, so `apt` installs anything missing.

## AppImage

`./packaging/build-appimage.sh` (needs `appimagetool`). Output: `artifacts/BitBrushLX-x86_64.AppImage`.

## Flatpak

`flatpak-builder --force-clean build packaging/flatpak/org.bitbrushlx.BitBrushLX.yml` using the
`org.freedesktop.Sdk.Extension.dotnet10` extension. The manifest builds from the repository directory.

## Other architectures

`win-x64` and `osx-arm64` are expected to build (`-r win-x64`, `-r osx-arm64`); they are not verified in
this Linux environment.
