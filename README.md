<div align="center">

<img src="packaging/bitbrushlx.svg" width="112" alt="BitBrushLX logo">

# BitBrushLX

**A fast, friendly image editor built for Linux.**

Layers, selections, painting and pixel-art tools, and more than 150 effects with live preview.<br>
One package, no account, free and open source.

[![Release](https://img.shields.io/github/v/release/ClaudiuJitea/BitBrushLX?include_prereleases&label=release&color=3b82f6)](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/ClaudiuJitea/BitBrushLX/total?label=downloads&color=3b82f6)](https://github.com/ClaudiuJitea/BitBrushLX/releases)
![Platform](https://img.shields.io/badge/platform-Linux%20x64-informational)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

[**Download**](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest) ·
[Features](#features) ·
[Shortcuts](#keyboard-shortcuts) ·
[Build from source](#build-from-source) ·
[Report a bug](https://github.com/ClaudiuJitea/BitBrushLX/issues)

<img src="docs/screenshots/main.png" alt="BitBrushLX with a six-layer landscape open, showing the tools, colors, layers and history panels" width="100%">

</div>

## Why BitBrushLX

- **Easy to pick up.** Tools on the left, their options on top, and colors, layers and history on the right.
- **See it before you apply it.** Effects preview on your actual image at full resolution and render in the background, so you can cancel at any time.
- **Your work is protected.** Saves never leave a half-written file, crash recovery is automatic, and the history panel takes you back to any step.
- **Everything is included.** The package bundles the .NET runtime and a pack of 106 extra effects and tools.

## Install

For Ubuntu, Debian, Linux Mint, Pop!_OS, Zorin OS and other Debian-based systems (64-bit Intel/AMD).

1. Download `bitbrushlx_0.2.15_amd64.deb` from the [latest release](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest).
2. Double-click the file and choose **Install**.
3. Open **BitBrushLX** from your applications menu.

Prefer the terminal? Run this in the download folder:

```bash
sudo apt install ./bitbrushlx_0.2.15_amd64.deb
```

Any missing system libraries are installed automatically. Installing a newer version upgrades the app in
place, and `sudo apt remove bitbrushlx` uninstalls it.

On another distribution, [build from source](#build-from-source) or use the AppImage and Flatpak recipes in
[`packaging/`](packaging/README.md).

## Features

### Paint and draw

- Paintbrush, eraser, paint bucket, clone stamp, recolor and color picker, with pen pressure support
- Gradients in 7 types and 3 repeat modes, lines and curves with dashes and caps, 16 shapes, and text
- Rectangle, ellipse, lasso and magic-wand selections that you can add, subtract, intersect or invert

### Pixel art

- Hard-edged pencil from 1 to 64 px with a square or round tip
- Pixel-perfect mode removes the extra corner pixels from freehand lines
- Hold `Shift` for straight lines with even steps, or `Shift`+click to join to the last point
- Auto-erase, a pixel grid and zoom up to 3200%

<img src="docs/screenshots/pixel-art.png" alt="Drawing a mushroom sprite with the pencil tool and its pixel-perfect option" width="100%">

### Layers and history

- Layers with opacity, 14 blend modes, drag-to-reorder, merge, duplicate, flip and rotate
- Several images open at once in tabs, with a marker for unsaved changes
- A history panel that jumps to any step; large steps move to disk instead of filling memory

### Effects and adjustments

- **14 adjustments**, including Curves, Levels, Hue / Saturation, Exposure, Temperature / Tint and Highlights / Shadows
- **50 effects** across Artistic, Blurs, Color, Distort, Noise, Object, Photo, Render and Stylize
- **106 more in the bundled [plugin pack](PluginsBitBrushLX)**, including Liquify, Smudge, Grid Warp, Drop Shadow,
  text effects and the full BoltBait collection

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/effect-curves.png" alt="Curves dialog with a histogram"></td>
    <td width="50%" align="center"><img src="docs/screenshots/effect-levels.png" alt="Levels dialog with input and output histograms"></td>
  </tr>
  <tr>
    <td align="center"><b>Curves</b> with a histogram and free control points</td>
    <td align="center"><b>Levels</b> with per-channel control</td>
  </tr>
</table>

### At home on Linux

- Dark, light and system themes, with HiDPI scaling
- Opens images from your file manager and keeps its settings in `~/.config/BitBrushLX`

<img src="docs/screenshots/light.png" alt="BitBrushLX in the light theme" width="100%">

## File formats

| Format | Open | Save | Notes |
|---|:---:|:---:|---|
| BBLX | ✓ | ✓ | Native format; keeps every layer, blend mode and opacity |
| PNG, JPEG, WebP, BMP, TIFF, TGA | ✓ | ✓ | Layers are flattened when saving |
| GIF | ✓ | ✓ | Saves a single frame |
| ICO | ✓ | ✓ | Saves a single image size |
| DDS | ✓ | ✓ | Saves uncompressed |

## Keyboard shortcuts

| Tools | Key | | Editing | Keys |
|---|---|---|---|---|
| Paintbrush / Pencil / Eraser | `B` / `P` / `E` | | New / Open / Save | `Ctrl+N` / `Ctrl+O` / `Ctrl+S` |
| Paint bucket / Gradient | `F` / `G` | | Save as | `Ctrl+Shift+S` |
| Color picker / Clone stamp | `K` / `L` | | Undo / Redo | `Ctrl+Z` / `Ctrl+Y` |
| Recolor / Text / Shapes | `R` / `T` / `O` | | Cut / Copy / Paste | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| Selection tools / Magic wand | `S` / `Shift+S` | | Select all / Deselect / Invert | `Ctrl+A` / `Ctrl+D` / `Ctrl+I` |
| Move pixels / Move selection | `M` / `Shift+M` | | Fill / Erase selection | `Backspace` / `Delete` |
| Zoom / Pan | `Z` / `H` | | Add / Duplicate layer | `Ctrl+Shift+N` / `Ctrl+Shift+D` |
| Brush size down / up | `[` / `]` | | Resize image | `Ctrl+R` |
| Swap / Reset colors | `X` / `D` | | Repeat last effect | `Ctrl+F` |

`S` and `O` cycle through the tools that share the key.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/ClaudiuJitea/BitBrushLX.git
cd BitBrushLX
dotnet run --project src/BitBrush.App    # run the app
dotnet test BitBrushLX.slnx              # run the tests
./packaging/build-deb.sh                 # build the .deb into artifacts/
```

<details>
<summary><b>Project layout</b></summary>

| Path | Contents |
|---|---|
| `src/BitBrush.Core` | Pixels, surfaces, documents and layers, blending, selections, resampling |
| `src/BitBrush.Imaging` | Effect framework and all built-in effects and adjustments |
| `src/BitBrush.IO` | File formats and the `.bblx` container |
| `src/BitBrush.History` | Undo and redo with compressed history |
| `src/BitBrush.Tools` | Painting, selection, gradient, shape and text tools |
| `src/BitBrush.Plugins.Abstractions` | Public plugin API |
| `src/BitBrush.App` | The Avalonia desktop application |
| `PluginsBitBrushLX/` | The bundled plugin pack: sources, prebuilt DLLs and scripts |
| `tests/`, `bench/` | xUnit test suites and benchmarks |

</details>

## Documentation

- [Architecture](docs/ARCHITECTURE.md) and [design decisions](docs/design/decisions.md)
- [Feature checklist](docs/FEATURES.md) and [known limitations](docs/GAPS.md)
- [Packaging](packaging/README.md): `.deb`, AppImage, Flatpak and portable mode
- Writing a plugin: start from the [sample plugin](samples/BitBrush.SamplePlugin)

## Contributing

Bug reports and ideas are welcome in the [issue tracker](https://github.com/ClaudiuJitea/BitBrushLX/issues).
For a bug, include your distribution, the BitBrushLX version from the About dialog and the steps to reproduce it.
Before opening a pull request, run `dotnet test BitBrushLX.slnx`.

## License and credits

BitBrushLX is released under the [MIT License](LICENSE). It is built with [Avalonia](https://avaloniaui.net) and
[SkiaSharp](https://github.com/mono/SkiaSharp); all dependencies are listed in [third-party components](docs/THIRD-PARTY.md).
The plugin pack reimplements work by several original authors, credited with their terms in
[CREDITS.md](PluginsBitBrushLX/CREDITS.md).
