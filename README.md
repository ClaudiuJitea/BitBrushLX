<div align="center">

<img src="packaging/bitbrushlx.svg" width="96" alt="BitBrushLX logo">

# BitBrushLX

**A fast, friendly raster image editor built for Linux.**

Layers, selections, painting tools and 60+ effects with live preview, in a clean dark interface.

[![Release](https://img.shields.io/github/v/release/ClaudiuJitea/BitBrushLX?include_prereleases&label=release)](https://github.com/ClaudiuJitea/BitBrushLX/releases)
![Platform](https://img.shields.io/badge/platform-Linux-informational)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

<img src="docs/screenshots/main.png" alt="BitBrushLX main window with a layered image open" width="100%">

</div>

## Download

**Ubuntu, Debian, Linux Mint, Pop!_OS, Zorin and other Debian-based systems**

1. Download `bitbrushlx_0.2.10_amd64.deb` from the [latest release](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest).
2. Double-click the file and choose **Install**.
3. Open **BitBrushLX** from your applications menu.

Nothing else is needed: the package bundles its own .NET runtime, and any missing system libraries are
installed automatically. Prefer the terminal?

```bash
sudo apt install ./bitbrushlx_0.2.10_amd64.deb
```

To uninstall, remove it from App Center or run `sudo apt remove bitbrushlx`.

## Features

**Layers and documents**
- Multiple documents in tabs, with an unsaved-changes marker
- Layers with visibility, opacity, 14 blend modes, drag-to-reorder, merge, duplicate, flip and rotate
- Undo history panel: jump to any step; large steps spill to disk instead of filling memory

**Tools**
- Rectangle, ellipse, lasso and magic-wand selection with replace / union / exclude / intersect / xor
- Paintbrush, pencil, eraser, paint bucket, clone stamp, recolor and colour picker
- Gradients (7 types × 3 repeat modes), lines and curves with dashes and caps, 16 shape kinds, text
- Pen pressure support

**Effects and adjustments**
- 14 adjustments: Curves, Levels, Hue / Saturation, Brightness / Contrast, Exposure, Temperature / Tint,
  Highlights / Shadows, Black and White, Sepia, Posterize, Auto-Level and more
- 50 effects across Artistic, Blurs, Color, Distort, Noise, Object, Photo, Render and Stylize
- Every effect has a live, full-resolution preview, and renders in the background with a cancel button

**Plugin pack (bundled)**
- 106 more effects and tools from [PluginsBitBrushLX](PluginsBitBrushLX), installed with the app: the full BoltBait
  collection, dpy's text effects (Circle, Spiral, Wave and Rotate Text, Text+, Speech Bubble), Liquify, Smudge, Grid Warp, Twist, Splatter, Curves+, Gradient Mapping, Duotones, Drop Shadow and more
- Interactive paint-on-canvas tools with their own palette, brush ring, zoom and undo
- Plugins use the app's own theme, controls and vector icons

**Files**
- Open and save PNG, JPEG, WebP, GIF, BMP, TIFF, TGA, DDS and ICO
- Native layered `.bblx` format that keeps every layer, blend mode and opacity
- Safe saves: the original file is never left half-written, even if the disk fills up
- Automatic crash recovery

**Linux-native**
- Works on Wayland and X11, follows HiDPI scaling
- Settings in `~/.config/BitBrushLX`, opens files passed from the file manager
- Dark, light and system themes

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/effect-curves.png" alt="Curves adjustment with histogram and live preview"></td>
    <td width="50%"><img src="docs/screenshots/effect-bokeh-blur.png" alt="Bokeh Blur effect dialog with live preview"></td>
  </tr>
  <tr>
    <td align="center"><b>Curves</b> with an input histogram and live preview</td>
    <td align="center"><b>Effects</b> render live at full resolution</td>
  </tr>
</table>

<p align="center"><img src="docs/screenshots/about.png" alt="About BitBrushLX dialog" width="420"></p>

## Keyboard shortcuts

| Action | Shortcut | | Action | Shortcut |
|---|---|---|---|---|
| New / Open / Save | `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | | Select all / Deselect | `Ctrl+A` / `Ctrl+D` |
| Save As | `Ctrl+Shift+S` | | Invert selection | `Ctrl+I` |
| Undo / Redo | `Ctrl+Z` / `Ctrl+Y` | | Swap / reset colours | `X` / `D` |
| Cut / Copy / Paste | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` | | Brush size | `[` / `]` |
| Fill selection | `Backspace` | | Full screen | `F11` |

Pressing a tool's letter key again cycles through the tools that share it.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/ClaudiuJitea/BitBrushLX.git
cd BitBrushLX
dotnet run --project src/BitBrush.App        # run it
dotnet test BitBrushLX.slnx                  # run the test suite
./packaging/build-deb.sh                     # build artifacts/bitbrushlx_<version>_amd64.deb
```

More packaging options (AppImage, Flatpak, portable mode) are described in [`packaging/README.md`](packaging/README.md).

## Project layout

| Path | Contents |
|---|---|
| `src/BitBrush.Core` | Pixels, surfaces, documents and layers, blending, selections, resampling |
| `src/BitBrush.Imaging` | Effect framework and all effects and adjustments |
| `src/BitBrush.IO` | File formats and the `.bblx` container |
| `src/BitBrush.History` | Undo/redo with compressed history |
| `src/BitBrush.Tools` | Painting, selection, gradient, shape and text tools |
| `src/BitBrush.Plugins.Abstractions` | Public plugin API ([sample plugin](samples/BitBrush.SamplePlugin)) |
| `src/BitBrush.App` | The Avalonia desktop application |
| `PluginsBitBrushLX/` | The bundled plugin pack: sources, prebuilt DLLs in `dist/`, build and install scripts |
| `tests/`, `bench/` | xUnit test suites and benchmarks |

Design notes live in [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) and the decision records in
[`docs/design/decisions.md`](docs/design/decisions.md). Known limitations are tracked in
[`docs/GAPS.md`](docs/GAPS.md).

## License

[MIT](LICENSE). Third-party components are listed in [`docs/THIRD-PARTY.md`](docs/THIRD-PARTY.md).
