<div align="center">

<img src="packaging/bitbrushlx.svg" width="112" alt="BitBrushLX logo">

# BitBrushLX

**A full-featured image editor for Linux that stays easy to use.**

Paint, retouch photos, compose with layers and draw pixel art,<br>
with more than 170 effects and adjustments. Free, open source and no account.

[![Release](https://img.shields.io/github/v/release/ClaudiuJitea/BitBrushLX?include_prereleases&label=release&color=3b82f6)](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest)
[![Tests](https://github.com/ClaudiuJitea/BitBrushLX/actions/workflows/tests.yml/badge.svg?branch=main)](https://github.com/ClaudiuJitea/BitBrushLX/actions/workflows/tests.yml)
[![Downloads](https://img.shields.io/github/downloads/ClaudiuJitea/BitBrushLX/total?label=downloads&color=3b82f6)](https://github.com/ClaudiuJitea/BitBrushLX/releases)
![Platform](https://img.shields.io/badge/platform-Linux%20x64-informational)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

### [Download for Linux](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest)

[Features](#features) ·
[Install](#install) ·
[File formats](#file-formats) ·
[Shortcuts](#keyboard-shortcuts) ·
[Build from source](#build-from-source) ·
[Report a bug](https://github.com/ClaudiuJitea/BitBrushLX/issues)

<img src="docs/screenshots/main.png" alt="BitBrushLX with a six-layer landscape open, showing the tools, colors, layers and history panels" width="100%">

</div>

## Highlights

<table>
  <tr>
    <td width="33%" valign="top"><b>Real layer work</b><br>Folders, masks, clipping, transparency lock and 14 blend modes.</td>
    <td width="33%" valign="top"><b>Expressive brushes</b><br>Brush tips, your own tips, pen pressure, smoothing and symmetry.</td>
    <td width="33%" valign="top"><b>Text stays text</b><br>Click a text at any time to change its words, font or color.</td>
  </tr>
  <tr>
    <td valign="top"><b>Live effects</b><br>Previews on your actual image at full resolution. Cancel at any time.</td>
    <td valign="top"><b>Pixel art</b><br>Pixel-perfect pencil, even lines, pixel grid and animated GIFs.</td>
    <td valign="top"><b>Your work is safe</b><br>Automatic crash recovery, and a history that jumps to any step.</td>
  </tr>
</table>

### New in 0.3

Layer folders, masks and clipping · editable text · brush tips and symmetry · guides and snapping · skew, distort and
perspective · animated GIFs · a Plugins window · command search with `Ctrl+E`.
[Read the full release notes](https://github.com/ClaudiuJitea/BitBrushLX/releases/tag/v0.3.0)

## Install

BitBrushLX comes as one package for Ubuntu, Debian, Linux Mint, Pop!_OS, Zorin OS and other Debian-based systems (64-bit Intel/AMD).

1. Download `bitbrushlx_0.3.0_amd64.deb` from the [latest release](https://github.com/ClaudiuJitea/BitBrushLX/releases/latest).
2. Double-click the file and choose **Install**.
3. Open **BitBrushLX** from your applications menu.

Prefer the terminal? Run this in the download folder:

```bash
sudo apt install ./bitbrushlx_0.3.0_amd64.deb
```

Any missing system libraries are installed automatically. Installing a newer version upgrades the app in
place, and `sudo apt remove bitbrushlx` uninstalls it.

On another distribution, [build from source](#build-from-source) or use the AppImage and Flatpak recipes in
[`packaging/`](packaging/README.md).

## Features

### Layers

<img src="docs/screenshots/layers.png" alt="A landscape in layer folders: a title on its own layer, a forest that fades out through a mask, and evening light clipped to the mountains" width="100%">

- **Folders**, also inside each other: move, hide, fade, blend, duplicate or merge everything in them as one
- **Masks** hide parts of a layer without erasing them, and can be painted on like any picture
- **Clipping** keeps shading and color inside the outline of the layer below
- **Transparency lock** recolors what is there without painting over its edges
- **14 blend modes** and opacity right in the panel; select several layers to group, merge or drag them together
- **Layer via copy** (`Ctrl+J`) puts a selection on a layer of its own

### Painting and drawing

- **Brush tips** such as chalk, splatter and calligraphy, or your own from any picture or selection
- **Symmetry** mirrors every stroke, or repeats it around the center up to 32 times
- **Steady lines** with smoothing, and `Shift`+click for a straight line from the last stroke
- **16 shapes, lines and curves**, with dashes, caps, opacity and blend modes
- **Gradients** in 7 types and 3 repeat modes
- **Clone stamp, recolor, paint bucket and eraser**, with pen pressure for the brushes
- **Swatches** you can edit in place, and GIMP and Paint.NET palettes

Shapes, lines, gradients, text and pasted images stay adjustable until you press `Enter`.

### Selecting and transforming

- **Rectangle, ellipse, lasso and magic wand** selections that add, subtract, intersect or invert
- **Refine** a selection: expand, contract, feather or turn it into a border
- **Move, resize, rotate, skew, distort** or pull pixels into perspective
- **Guides** dragged from the rulers, with snapping for selections, shapes and moved pixels
- **Fixed ratio or size** for exact crops

### Effects and adjustments

| Included | For example |
|---|---|
| **17 adjustments** | Curves, Levels, Hue / Saturation, Vibrance, Channel Mixer, Highlights / Shadows and more |
| **53 effects** | Gaussian Blur, High Pass, Tilt-Shift, Oil Painting, Clouds and more |
| **106 plugin effects** | Liquify, Smudge, Grid Warp, Drop Shadow, text effects and the full BoltBait collection, all in the bundled [plugin pack](PluginsBitBrushLX) |

Menus are sorted by what you want to do, and `Ctrl+E` finds any effect or command by name.

<img src="docs/screenshots/effect-liquify.png" alt="Pushing mountain peaks upward in the Liquify window" width="100%">

<table>
  <tr>
    <td width="50%" align="center"><img src="docs/screenshots/effect-curves.png" alt="Curves dialog with a histogram"></td>
    <td width="50%" align="center"><img src="docs/screenshots/effect-levels.png" alt="Levels dialog with input and output histograms"></td>
  </tr>
  <tr>
    <td align="center"><b>Curves</b> with a histogram and free control points</td>
    <td align="center"><b>Levels</b> with per-channel control</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/find.png" alt="Searching for blur in the Find Command window"></td>
    <td align="center"><img src="docs/screenshots/plugins.png" alt="Plugins window listing the bundled plugins"></td>
  </tr>
  <tr>
    <td align="center"><b>Find Command</b> for every effect and menu command</td>
    <td align="center"><b>Plugins</b> can be searched, switched off and added</td>
  </tr>
</table>

### Pixel art

<img src="docs/screenshots/pixel-art.png" alt="Drawing a mushroom sprite with the pencil tool and its pixel-perfect option" width="100%">

- **Hard-edged pencil** from 1 to 64 px with a square or round tip
- **Pixel-perfect mode** removes the extra corner pixels from freehand lines
- **Even lines** with `Shift`, auto-erase, a pixel grid and zoom up to 3200%
- **Animated GIFs** with a layer or folder for every frame, frame times and a preview

### At home on your desktop

- **Dark, light and system themes**, with HiDPI scaling
- **Several images at once** in tabs, with a marker for unsaved changes
- **Safe saving** that never leaves a half-written file
- **Private**: settings, recovery copies and the error log stay on your computer

<img src="docs/screenshots/light.png" alt="BitBrushLX in the light theme" width="100%">

## File formats

| Format | Open | Save | Notes |
|---|:---:|:---:|---|
| BBLX | ✓ | ✓ | Native format; keeps every layer, folder, mask, text and guide |
| PNG, JPEG, WebP, BMP, TIFF, TGA | ✓ | ✓ | Layers are flattened when saving; photos open the right way up and in the right colors |
| GIF | ✓ | ✓ | Opens and saves animations, with a layer for every frame, or a folder when saving; pixels are either opaque or transparent |
| ICO | ✓ | ✓ | Saves the sizes you choose, from 16 to 256 px, in one file |
| DDS | ✓ | ✓ | Saves uncompressed |

PNG, JPEG and WebP keep the photo information (date, camera, place). When you save, you can leave out the place or all
of it. PNG, JPEG, TIFF and BMP keep the resolution in DPI.

## Keyboard shortcuts

Press `F1` in the app for the full list. `S` and `O` cycle through the tools that share the key.

<details>
<summary><b>Show the most useful shortcuts</b></summary>

| Tools | Key | | Editing | Keys |
|---|---|---|---|---|
| Paintbrush / Pencil / Eraser | `B` / `P` / `E` | | New / Open / Save | `Ctrl+N` / `Ctrl+O` / `Ctrl+S` |
| Paint bucket / Gradient | `F` / `G` | | Save as | `Ctrl+Shift+S` |
| Color picker / Clone stamp | `K` / `L` | | Undo / Redo | `Ctrl+Z` / `Ctrl+Y` |
| Recolor / Text / Shapes | `R` / `T` / `O` | | Cut / Copy / Paste | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| Selection tools / Magic wand | `S` / `Shift+S` | | Select all / Deselect / Invert | `Ctrl+A` / `Ctrl+D` / `Ctrl+I` |
| Move pixels / Move selection | `M` / `Shift+M` | | Fill / Erase selection | `Backspace` / `Delete` |
| Zoom / Pan | `Z` / `H` | | Add / Duplicate layer | `Ctrl+Shift+N` / `Ctrl+Shift+D` |
| Brush size down / up | `[` / `]` | | Layer via copy / Merge down | `Ctrl+J` / `Ctrl+M` |
| Swap / Reset colors | `X` / `D` | | Layer above / below | `Page Up` / `Page Down` |
| Pick a color while painting | `Alt`+click | | Folder from layers / Ungroup | `Ctrl+G` / `Ctrl+Shift+G` |
| Clip to the layer below | `Ctrl+Alt+G` | | Resize image | `Ctrl+R` |
| Pan with any tool | `Space`+drag | | Find a command or effect | `Ctrl+E` |
| Nudge by 1 px / 10 px | arrows / `Shift`+arrows | | Repeat last effect | `Ctrl+F` |
| Distort / Perspective (Move pixels) | `Ctrl` / `Ctrl+Shift`+drag a corner | | Skew (Move pixels) | `Ctrl`+drag an edge |

</details>

## Build from source

BitBrushLX is written in C# with Avalonia. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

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
If the app showed an error, **Help > Error Log** has the details. The log stays on your computer.
Before opening a pull request, run `dotnet test BitBrushLX.slnx`.

## License and credits

BitBrushLX is released under the [MIT License](LICENSE). It is built with [Avalonia](https://avaloniaui.net) and
[SkiaSharp](https://github.com/mono/SkiaSharp); all dependencies are listed in [third-party components](docs/THIRD-PARTY.md).
The plugin pack reimplements work by several original authors, credited with their terms in
[CREDITS.md](PluginsBitBrushLX/CREDITS.md).
