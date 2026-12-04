# dpy Pack port notes

`src/DpyPack` is a source port of dpy's **dpyplugins 8.1** (Paint.NET 3.5-era effect plugins, 2014) to the
BitBrushLX effect contract. It builds one assembly, `PluginsBitBrushLX.DpyPack.dll`, with 16 effects. The
original DLLs were inspected with REA (`inspect_managed_artifact` / `inspect_managed_members`) and their
decompiled C# was the behavioural reference; no Paint.NET, GDI+ or WinForms assembly is loaded at run time.
The inventory of the originals is in [REA-INVENTORY.md](REA-INVENTORY.md#dpyplugins-81).

## Effects

| Original DLL | Effect | Menu |
|---|---|---|
| `Alpha_to_0.dll` | Alpha to 0 | Effects › Object |
| `Alpha_to_255.dll` | Alpha to 255 | Effects › Object |
| `AA's_Assistant.dll` | AA's Assistant | Effects › Object |
| `pxEexpansion.dll` | 1px Expansion | Effects › Object |
| `BlackandAlpha+.dll` | Black and Alpha+ | Adjustments |
| `dpyColorBalance.dll` | Color Balance+ | Adjustments |
| `Metallize.dll` | Metallize | Effects › Color |
| `MultiThreshold.dll` | Multi-Threshold | Effects › Color |
| `Perspective.dll` | Perspective | Effects › Distort |
| `Rotate_Zoom+.dll` | Rotate / Zoom+ | Effects › Distort |
| `CircleText.dll` | Circle Text | Effects › Text |
| `RotateText.dll`, `RotateTextSUI.dll` | Rotate Text | Effects › Text |
| `SpiralText.dll` | Spiral Text | Effects › Text |
| `WaveText.dll`, `WaveTextSUI.dll` | Wave Text | Effects › Text |
| `Textplus.dll` | Text+ | Effects › Text |
| `SpeechBubble.dll` | Speech Bubble | Effects › Text |

`RotateTextSUI` and `WaveTextSUI` are reduced-option copies of Rotate Text (three lines instead of four, 30°
default) and Wave Text (no bold or italic), so their settings are covered by those two effects rather than
listed twice. The underscored and run-together original names (`Alpha_to_0`, `AA's_Assistant`,
`RotateText`) are written as words, like the rest of the menus.

## Host adaptation

| Area | Original | Port |
|---|---|---|
| Contract | `PaintDotNet.Effects.Effect` / `PropertyBasedEffect` | `BitBrush.Imaging.IEffect` in one `IEffectPlugin` |
| Settings | IndirectUI property sheets, TextPlus's own WinForms dialog | the host's themed effect dialog; dependent settings use `EnabledIf` / `DisabledIf` |
| Text engine | GDI+ and Windows fonts | SkiaSharp 2.88.9, the engine, font list and pixel sizes of BitBrushLX's Text tool (the host's copy is used; it is not bundled) |
| Fonts | installed-font drop-down | a drop-down of the installed fonts, starting on the Text tool's default font |
| Multi-line text | WinForms text boxes | the host's multi-line text setting (`EffectProperty.MultilineText`, BitBrushLX 0.2.5) |
| Icons | a PNG per effect, shown by Paint.NET | not used: BitBrushLX menus carry no per-effect icons, so the effects sit in the host's own themed menus like the rest of the pack |
| Positions | relative to the selection | centred point settings (-1..1) with the host's click-to-place picker, placed in the selection like the other packs |

## Fixes and improvements over the first port

The first port of these effects (built outside this repository) was reviewed line by line before the merge.

* **Positions inside a selection.** Text+, Speech Bubble and Rotate Text measured their position from the
  selection's size but drew from the image's top-left, so with a selection away from the corner the text
  landed outside it. All text effects now place their point inside the selection.
* **1px Expansion** missed the selection's left edge (a branch tested `x == Right`, which never happens) and
  overwrote opaque pixels with their neighbours, shifting a solid picture one pixel up-left. It now only fills
  the not-fully-opaque pixels next to opaque ones, with the average of those neighbours.
* **Perspective**: "Link ratio 1 and ratio 2" was applied after ratio 2 had already been used, so linked
  output mixed both ratios. Ratio 2 is now disabled while linked.
* **Rotate / Zoom+ and Perspective** interpolate with alpha-weighted (premultiplied) colours, so the colour
  of transparent pixels no longer darkens rotated, zoomed or tilted edges.
* **Wave Text** added the start angle in degrees to a phase in radians; it is converted.
* **Text+** rotated after stretching, which skewed rotated text with an aspect ratio other than 1; it now
  rotates first. The text colour's alpha is respected. Vertical text without a fixed pitch steps by the
  line height. "Clear the canvas first" is off by default, so opening the effect does not wipe the layer.
* **Speech Bubble** centres its text in the bubble (the original pinned it 10 px from the corner), and the
  ellipse without an outline no longer shows an outline-coloured fringe. The rounded rectangle is drawn as
  one rounded shape instead of overlapping rectangles and ellipses.
* **AA's Assistant**: the original's eleven edge and corner kernels are one kernel that leaves out samples
  outside the selection and renormalises its weights.
* **Black and Alpha+** and **Multi-Threshold** keep transparent areas transparent (the result's alpha is
  limited by the pixel's own alpha).
* **Color Balance+** and **Metallize** use lookup tables instead of evaluating power and sine curves per
  pixel. Metallize's band count is a labelled choice, its colour mode is disabled in grey-scale mode, and
  the unused fourth colour mode is gone.
* Useful defaults: the text effects start with sample text (an empty field drew nothing), Multi-Threshold
  starts at threshold 128, and Color Balance+ on midtones.
* Text drawing works on the selection only, converted to premultiplied alpha for Skia and back, and writes
  back only the pixels it drew on, so the colour stored in fully transparent pixels survives.

## Known differences

* GDI+ and Skia measure glyphs differently, so character positions can differ by a pixel or two from the
  originals with proportional fonts.
* Font sizes are pixels, as in BitBrushLX's Text tool, where the originals used points.
* The font setting stores the font's position in the installed-font list; if fonts are added or removed,
  a remembered setting can point to a neighbouring font.
* Perspective, Rotate / Zoom+ and AA's Assistant are floating-point transcriptions: visually equivalent to
  the originals, not bit-identical.

## Checks

`tests/Smoke` loads the pack through BitBrushLX's plugin loader, renders every effect at its defaults and at
every setting's limits, and checks: Alpha to 0 then Alpha to 255 restores the picture; 1px Expansion grows a
square by one pixel and leaves opaque images alone; Color Balance+ and Rotate / Zoom+ are identities at
neutral settings; linked Perspective equals the same ratio entered twice; rotated white-on-transparent edges
stay white; and every text effect draws its default text, inside the selection when there is one.
