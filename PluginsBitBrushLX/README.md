# PluginsBitBrushLX

A collection of 32 effect, adjustment and tool plugins for [BitBrushLX](https://github.com/ClaudiuJitea/BitBrushLX),
the Linux image editor. Each plugin has its C# source code in `src/` and a ready-to-use binary in `dist/`.
The pack includes the full **BoltBait** collection (47 effects plus its 61 custom shapes, drawn by a Shapes effect) and
**dpy**'s dpyplugins 8.1 (16 effects, including six text effects) alongside the original 42 effects.

## Requirements

* BitBrushLX **0.2.5** or newer for this build of the pack: the dpy text effects use multi-line text
  settings, which earlier versions cannot load. BitBrushLX ships the pack preinstalled; the 0.2.1 and 0.2.0
  packs match those releases. The plugins use the extended plugin API: settings rules and colour wheels,
  gradient, curve, file and button properties, palette colours, the clipboard, selection-edge effects and
  interactive tools.
* To build from source: the .NET 10 SDK.

## Install the prebuilt plugins

```bash
./install.sh
```

This copies `dist/PluginsBitBrushLX.*.dll` into `~/.local/share/BitBrushLX/Effects`. Restart BitBrushLX and
the plugins appear in their menus. The plugin folder is also shown in BitBrushLX under **Help → Plugins**.

To install a single plugin, copy just its DLL, for example:

```bash
mkdir -p ~/.local/share/BitBrushLX/Effects
cp dist/PluginsBitBrushLX.DropShadow.dll ~/.local/share/BitBrushLX/Effects/
```

## Plugins

| Plugin | Effects | Menu | Source | Binary |
|---|---|---|---|---|
| Blurs | Average Blur, Smart Blur | Blurs | [src/Blurs](src/Blurs) | `dist/PluginsBitBrushLX.Blurs.dll` |
| BoltBait Pack | Alpha to Gray, Apply Mask, Black and White+, Calendar, Chart or Graph, Color Balance, Combined Adjustments, Combined Photo Effects, Complementary Colors, Dimensions, Dream, Drop Shadow+, Edge Detect Classic, Feather/Bevel/Inner Shadow/Outline Object, Feather/Bevel/Inner Shadow/Outline Selection, Fill from File/Clipboard, Flames, Flip Horizontal/Vertical, Floyd–Steinberg Dithering, Gaussian Blur+, Gradient, Grid / Checkerboard, Gray to Alpha, Hue / Saturation+, Landscape Sharpen, Level Horizon, Meme Maker, Oil Painting+, Paste Alpha, Pastel, Polygon / Stars, Remove Dust, Seam Carving, Shapes (61 custom shapes), Sharpen Classic, Switch Alpha to Gray, Text Fun Factory, Transparency, Vignette+ | all menus | [src/BoltBaitPack](src/BoltBaitPack) | `dist/PluginsBitBrushLX.BoltBaitPack.dll` |
| BordersNShapes | Borders N' Shapes | Render | [src/BordersNShapes](src/BordersNShapes) | `dist/PluginsBitBrushLX.BordersNShapes.dll` |
| ColorAccent | Color Accent | Color | [src/ColorAccent](src/ColorAccent) | `dist/PluginsBitBrushLX.ColorAccent.dll` |
| ColorMatch | Color Match | Color | [src/ColorMatch](src/ColorMatch) | `dist/PluginsBitBrushLX.ColorMatch.dll` |
| CurvesPlus | Curves+ | Color | [src/CurvesPlus](src/CurvesPlus) | `dist/PluginsBitBrushLX.CurvesPlus.dll` |
| dpy Pack | 1px Expansion, AA's Assistant, Alpha to 0, Alpha to 255, Black and Alpha+, Circle Text, Color Balance+, Metallize, Multi-Threshold, Perspective, Rotate / Zoom+, Rotate Text, Speech Bubble, Spiral Text, Text+, Wave Text | Object, Adjustments, Color, Distort, Text | [src/DpyPack](src/DpyPack) | `dist/PluginsBitBrushLX.DpyPack.dll` |
| DropShadow | Drop Shadow | Object | [src/DropShadow](src/DropShadow) | `dist/PluginsBitBrushLX.DropShadow.dll` |
| Duotones | Duotone Light, Duotone Ink on Paper, Duotone Recolor | Color | [src/Duotones](src/Duotones) | `dist/PluginsBitBrushLX.Duotones.dll` |
| FadeEdge | Fade Edge | Photo | [src/FadeEdge](src/FadeEdge) | `dist/PluginsBitBrushLX.FadeEdge.dll` |
| Film | Film | Photo | [src/Film](src/Film) | `dist/PluginsBitBrushLX.Film.dll` |
| Gradient | Gradient | Render | [src/Gradient](src/Gradient) | `dist/PluginsBitBrushLX.Gradient.dll` |
| GradientBars | Gradient Bars | Render | [src/GradientBars](src/GradientBars) | `dist/PluginsBitBrushLX.GradientBars.dll` |
| GradientBlocks | Gradient Blocks | Blurs | [src/GradientBlocks](src/GradientBlocks) | `dist/PluginsBitBrushLX.GradientBlocks.dll` |
| GradientGrid | Gradient Grid | Render | [src/GradientGrid](src/GradientGrid) | `dist/PluginsBitBrushLX.GradientGrid.dll` |
| GradientMapping | Gradient Mapping | Color | [src/GradientMapping](src/GradientMapping) | `dist/PluginsBitBrushLX.GradientMapping.dll` |
| Grid | Gridlines | Render | [src/Grid](src/Grid) | `dist/PluginsBitBrushLX.Grid.dll` |
| GridWarp | Grid Warp | Tools | [src/GridWarp](src/GridWarp) | `dist/PluginsBitBrushLX.GridWarp.dll` |
| Jitter | Jitter | Distort | [src/Jitter](src/Jitter) | `dist/PluginsBitBrushLX.Jitter.dll` |
| Liquify | Liquify | Tools | [src/Liquify](src/Liquify) | `dist/PluginsBitBrushLX.Liquify.dll` |
| MakeTransparent | Make Color Transparent | Color | [src/MakeTransparent](src/MakeTransparent) | `dist/PluginsBitBrushLX.MakeTransparent.dll` |
| Monochromes | Grayscale on Colored Paper, Monochrome Ink on Paper, Cyanotype, Monochrome Recolor | Color | [src/Monochromes](src/Monochromes) | `dist/PluginsBitBrushLX.Monochromes.dll` |
| ObjectAlign | Vertical: Top, Vertical: Bottom, Horizontal: Left, Horizontal: Right, Center Horizontally, Center Vertically, Center Both | Object | [src/ObjectAlign](src/ObjectAlign) | `dist/PluginsBitBrushLX.ObjectAlign.dll` |
| OutlineObject | Outline Object | Object | [src/OutlineObject](src/OutlineObject) | `dist/PluginsBitBrushLX.OutlineObject.dll` |
| PixelatePlus | Pixelate+ | Blurs | [src/PixelatePlus](src/PixelatePlus) | `dist/PluginsBitBrushLX.PixelatePlus.dll` |
| RandomEffect | Random Effect | Effects | [src/RandomEffect](src/RandomEffect) | `dist/PluginsBitBrushLX.RandomEffect.dll` |
| RandomShapeFill | Random Shape Fill | Render | [src/RandomShapeFill](src/RandomShapeFill) | `dist/PluginsBitBrushLX.RandomShapeFill.dll` |
| Smudge | Smudge | Tools | [src/Smudge](src/Smudge) | `dist/PluginsBitBrushLX.Smudge.dll` |
| Splatter | Splatter | Tools | [src/Splatter](src/Splatter) | `dist/PluginsBitBrushLX.Splatter.dll` |
| Stitch | Stitch | Distort | [src/Stitch](src/Stitch) | `dist/PluginsBitBrushLX.Stitch.dll` |
| Trail | Trail | Object | [src/Trail](src/Trail) | `dist/PluginsBitBrushLX.Trail.dll` |
| Twist | Twist | Tools | [src/Twist](src/Twist) | `dist/PluginsBitBrushLX.Twist.dll` |

106 effects in 32 plugins. The port notes, including the deliberate host adaptations, are in
[BOLTBAIT.md](BOLTBAIT.md) and [DPY.md](DPY.md); the REA managed inventory of the original DLLs is in
[REA-INVENTORY.md](REA-INVENTORY.md).

## Build from source

```bash
./build.sh
```

This builds the solution in Release, refreshes `dist/` with the plugin DLLs, and runs the smoke test
(`tests/Smoke`). The smoke test loads the DLLs through BitBrushLX's own plugin loader and renders every effect
with its defaults and with each property at its limits. It also checks the Object Align results, on the whole
layer and inside a selection, and the behaviour of the BoltBait and dpy ports.

The plugins compile against the BitBrushLX contract assemblies in `lib/`. After changing the BitBrushLX plugin API,
build BitBrushLX in Release and refresh them:

```bash
./sync-lib.sh /path/to/BitBrushLX
```

## Repository layout

| Path | Contents |
|---|---|
| `src/<Plugin>/` | Source code of one plugin; builds `PluginsBitBrushLX.<Plugin>.dll` |
| `src/BoltBaitPack/` | BoltBait effect pack; 48 effects sharing one assembly, with the 61 BoltBait shapes embedded from `Shapes/` |
| `src/DpyPack/` | dpy effect pack; 16 effects sharing one assembly, text drawn with the host's SkiaSharp |
| `BOLTBAIT.md` | Port notes and per-effect deviations for the BoltBait pack |
| `DPY.md` | Port notes, fixes and deviations for the dpy pack |
| `REA-INVENTORY.md` | REA managed inventory of the 38 BoltBait and 18 dpy DLLs (assemblies, versions, hashes) |
| `shared/Compat/` | Pixel maths, blend modes and the paint-tool session shared by several plugins |
| `shared/Kernels/` | Disk kernels and colour helpers shared by the photo and blur plugins |
| `shared/Text/` | Text drawn with the host's SkiaSharp: fonts, wrapping, fitting; used by the BoltBait and dpy packs |
| `dist/` | Prebuilt plugin binaries |
| `lib/` | BitBrushLX host contract assemblies the plugins compile against |
| `tests/Smoke/` | Load-and-render smoke test |

## License

MIT, see [LICENSE](LICENSE). The original authors of the algorithms are credited in [CREDITS.md](CREDITS.md).
