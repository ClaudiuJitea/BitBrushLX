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

### Paint and draw

- Paintbrush, eraser, paint bucket, clone stamp, recolor and color picker, with pen pressure support
- Brush tips such as chalk, splatter and calligraphy, or your own from any picture or selection
- Symmetry that mirrors every stroke or repeats it around the center, up to 32 times
- Smoothing for steady brush strokes, and `Shift`+click for a straight line from the last one
- Gradients in 7 types and 3 repeat modes, lines and curves with dashes and caps, 16 shapes, and text
- Gradients, shapes, lines, text and pasted images stay adjustable until you press `Enter`
- Text stays text: click it with the Text tool at any time to change the words, font or color
- Move, resize, rotate, skew and distort pixels, or pull them into perspective
- Guides from the rulers that selections, shapes and moved pixels snap to
- Rectangle, ellipse, lasso and magic-wand selections that you can add, subtract, intersect or invert, and then
  expand, contract, feather or turn into a border; with a fixed ratio or size when you need one
- Your own swatches: edit them in place, or open GIMP and Paint.NET palettes

### Pixel art

- Hard-edged pencil from 1 to 64 px with a square or round tip
- Pixel-perfect mode removes the extra corner pixels from freehand lines
- Hold `Shift` for straight lines with even steps, or `Shift`+click to join to the last point
- Auto-erase, a pixel grid and zoom up to 3200%

<img src="docs/screenshots/pixel-art.png" alt="Drawing a mushroom sprite with the pencil tool and its pixel-perfect option" width="100%">

### Layers and history

- Layers with opacity and 14 blend modes right in the panel, drag-to-reorder, merge, duplicate, flip and rotate
- Layer folders, also inside each other, that are moved, hidden, faded, blended and merged as one
- Layer masks hide parts of a layer without erasing them, and can be painted on like any picture
- Clip a layer to the one below it, so that shading and color stay inside its outline
- Lock a layer's transparency to recolor what is there without painting over its edges
- Copy a selection straight to its own layer, or select everything a layer contains
- Several images open at once in tabs, with a marker for unsaved changes
- A history panel that jumps to any step; large steps move to disk instead of filling memory

<img src="docs/screenshots/layers.png" alt="A landscape in layer folders: a title on its own layer, a forest that fades out through a mask, and evening light clipped to the mountains" width="100%">

### Effects and adjustments

- **17 adjustments**, including Curves, Levels, Hue / Saturation, Vibrance, Channel Mixer and Highlights / Shadows
- **53 effects**, from Gaussian Blur and High Pass to Tilt-Shift, Oil Painting and Clouds
- **106 more in the bundled [plugin pack](PluginsBitBrushLX)**, including Liquify, Smudge, Grid Warp, Drop Shadow,
  text effects and the full BoltBait collection
- Menus sorted by what you want to do: Blur, Sharpen and Repair, Photo, Artistic, Distort, Object, Render, Text and more
- Press `Ctrl+E` and type a few letters to find any effect or command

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
    <td align="center"><b>Find Command</b> (<code>Ctrl+E</code>) for every effect and menu command</td>
    <td align="center"><b>Plugins</b> can be searched, switched off and added</td>
  </tr>
</table>

### At home on Linux

- Dark, light and system themes, with HiDPI scaling
- Opens images from your file manager and keeps its settings in `~/.config/BitBrushLX`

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

`S` and `O` cycle through the tools that share the key. Press `F1` in the app for the full list.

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
If the app showed an error, **Help > Error Log** has the details. The log stays on your computer.
Before opening a pull request, run `dotnet test BitBrushLX.slnx`.

## License and credits

BitBrushLX is released under the [MIT License](LICENSE). It is built with [Avalonia](https://avaloniaui.net) and
[SkiaSharp](https://github.com/mono/SkiaSharp); all dependencies are listed in [third-party components](docs/THIRD-PARTY.md).
The plugin pack reimplements work by several original authors, credited with their terms in
[CREDITS.md](PluginsBitBrushLX/CREDITS.md).
