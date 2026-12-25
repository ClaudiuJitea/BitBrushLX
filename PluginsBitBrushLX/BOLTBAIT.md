# BoltBait Pack port notes

This assembly is a source port of BoltBait's Paint.NET 4.2/5.x effect collection (the 612 pack). The effect names, menu categories, property names, defaults and ranges follow
the shipped DLLs. The original binaries were inspected with REA (`inspect_managed_artifact` /
`inspect_managed_members`) and the decompiled C# was used as the behavioural reference; no Paint.NET or
BoltBait binary is loaded at runtime. The two dependency DLLs in the original pack
(`System.Data.SqlClient`, `System.Windows.Forms.DataVisualization`) are framework libraries pulled in by the
chart plugin and are not effects, so they are not shipped or ported.

## Shapes and palettes

The 612 pack also ships 61 custom shapes for Paint.NET's Shapes tool (`*.xaml`) and two palette files
(`Rainbow.txt`, `Small.txt`).

* **Shapes.** The XAML files are copied unchanged into `src/BoltBaitPack/Shapes/` and embedded in the
  assembly. `Support/ShapeGeometry.cs` reads them: path markup (`F0/F1 M L H V C S Q T A Z`), path figures
  with line, bezier, quadratic and arc segments, ellipse, line and rounded-rectangle geometries, geometry
  groups, and the nonzero/even-odd fill rules. BitBrushLX's Shapes tool has no plugin hook, so they are drawn
  by a **Shapes** effect (Render menu) with Paint.NET's draw modes: outline, filled, or filled with outline.
  It also has outline and fill palette colours, brush width, size, position, rotation, keep-aspect and
  anti-alias settings. The shape fits the layer or the selection bounds. Shapes that share a display name
  ("Cone", "Right Angle", "Right Curve") are numbered in the list.
* **Palettes.** These are Paint.NET palette files (96 `aarrggbb` entries). BitBrushLX's palette panel
  has no import and the plugin contract cannot change it, so they are not shipped. They are not
  kept in this repository.

## What is shared with the app

* Every effect is a normal `IEffect`, loaded by BitBrushLX's collectible plugin loader.
* Settings use the host's themed editors: sliders/steppers, combo boxes, colour pickers with the app's
  palette (`PaletteColorProperty`) and file pickers (`EffectFileSpec`).
* The effect menu, category badges, live full-resolution preview, cancel button and selection blending are
  all the host's existing UI, so the pack follows the app's dark/light themes automatically.
* The pack has no GDI+, WinForms or Direct2D dependency. Drawing effects use the small raster helper in
  `Support/Raster.cs`; text is drawn with the host's SkiaSharp through `shared/Text/SkiaText.cs`, in any installed font.

## Deliberate adaptations

These are the places where the Paint.NET host exposed something BitBrushLX's plugin contract does not.

| Area | Original | Port |
|---|---|---|
| Mask layer dropdowns (`Switch Alpha to Gray`, `Apply Mask`) | choose any open document layer | current layer, or an image file chosen with the themed file picker |
| Clipboard (`From Clipboard`, `Paste Alpha`) | reads the Paint.NET clipboard surface | read the clipboard image the host passes to clipboard-aware effects; an image file can be chosen instead, and **Use clipboard** switches back. Placement puts the image's centre on the chosen point of the layer or selection, (0, 0) being centred |
| Selection-only tools (`Outline/Feather/Bevel/Inner Shadow Selection`) | operate on the selection geometry | operate on the document selection's mask (the layer's alpha silhouette when nothing is selected). Outline Selection draws on, outside or inside the edge, so the host does not clip it to the selection; joins apply at straight-sided corners and dashes follow the edge's length |
| Text (`Text Fun Factory`, `Meme Maker`, `Calendar`, `Chart or Graph`, `Dimensions`) | DirectWrite/Impact/Arial via GDI+ | any installed font, chosen in the settings (Meme Maker starts with Impact or the closest installed face); characters the font lacks, such as emoji, come from another installed font |
| Oil/pencil/median/blur/sharpen/edge helpers | Paint.NET's built-in effects | transcriptions in `Support/Classic.cs` and the shared classic-maths file; mathematically close, not bit-identical |
| `Level Horizon` / `Dimensions` preview guides | interactive step-through drawing | the final guide/line is drawn directly; no modal preview wizard |
| `Chart or Graph`, `Calendar` data | custom WinForms dialogs | ordinary text properties with a compact documented syntax |
| `Seam Carving` | destructive effect with a warning dialog | cuts the requested number of least-energy seams in one pass, leaving transparent space at the edge |

## Icons and theme

The original BoltBait DLLs ship their own PNG icons. BitBrushLX's `IEffect` contract has no icon member, so the
pack does not inject Paint.NET artwork into the app: the effect menu, category badge and settings sheet are
drawn by the host with the current dark/light theme, accent colour, sliders, palette swatches and file
pickers. The pack therefore follows the app's UI and icon language rather than carrying a second icon set.
If the host later exposes an effect icon id, each effect can map to a vector icon without any behaviour
change.

## Host version and compatibility

The pack is compiled against the extended BitBrushLX plugin contract mirrored in `lib/` (BitBrushLX 0.2.0,
which first shipped this API; it was developed as the `plugin-host-api-wip` build, assembly version 0.1.3). It was verified with the real host loader and renderer
from that build (commit `9c8f8b1`): 1 plugin, 47 effects, 0 load errors (48 with the Shapes effect added later, verified with the smoke test), all effects render deterministically
at default and limit settings. The plain 0.1.2 app does not contain the extended property types, so it will
report the pack as an incompatible plugin; BitBrushLX 0.2.0 or newer is required, as the repository README states.
Since 0.2.1 the pack also uses `IDrawsOutsideSelection` (Outline Selection draws outside the selection) and the
clipboard image the host passes to clipboard-aware effects, and it is compiled against the 0.2.1 contract, so this
build of the pack needs BitBrushLX **0.2.1** or newer.

## Name overlap with the standalone plugins

`Outline Object` is also provided by the older standalone port in [`src/OutlineObject`](src/OutlineObject).
The two use the same display name but expose different settings (the standalone variant has Softness and a
blend mode; this pack's Object Tools variant has Length, anti-alias and an outline blur). Both are kept so
either can be installed; BitBrushLX lists plugins separately, so they can coexist if desired.

## Effect ids

All ids are prefixed `pluginsbitbrushlx.boltbait.` and are listed by the smoke test. The pack deliberately
keeps the original display names, including the `+` suffixes and the "Switch Alpha to Gray" / "Switch Gray
to Alpha" wording.

## Credits

BoltBait (the original author) for the algorithms and effect designs. The port keeps the original effect
names and settings; the host-specific plumbing and raster/text helpers are MIT-licensed with the rest of
PluginsBitBrushLX.
