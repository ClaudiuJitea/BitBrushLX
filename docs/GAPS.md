# BitBrushLX gap analysis

What BitBrushLX has built, what it has only partly built, and what it has not built. Everything here is
derived from the project's own files.

## How to read this

- **`docs/FEATURES.md` is the milestone view.** Its boxes mean "this area is built and its tests pass", so
  every box in it is ticked. A ticked box is not a claim that every capability in that area is complete.
- **This document is the status view.** It groups by *whether the capability exists*, in the order
  core → advanced.

The same criterion is used for a capability here as for a milestone there: it is **implemented** only when
the implementation exists *and* a test passes. Where only the implementation exists, the row says so.

## 1. Implemented

Ordered core → advanced. Each row names the code that carries it.

| Capability | Where |
|---|---|
| Straight-alpha BGRA32 pixel type with exact integer helpers (`FastScale`, exact division) | `src/BitBrush.Core/ColorBgra.cs` |
| Dense BGRA32 surface with 256×256 tile semantics for dirty-region work | `src/BitBrush.Core/Surface.cs` |
| Document and layer model: bottom-to-top layer list, name, visibility, opacity 0–255, blend mode, background flag, transparency lock, mask, clipping, text, frame time; guides; `Changed(RectI)` on every mutation | `src/BitBrush.Core/Document.cs` |
| All 14 blend modes, and the integer straight-alpha compositor with its exact division | `src/BitBrush.Core/BlendModes.cs`, `BlendOps.cs` |
| Layer folders, nested, with visibility, opacity and blend mode or pass through; grouping, moving, merging and duplicating them | `LayerFolder.cs`, `Compositor.cs` in `src/BitBrush.Core/`, `MainWindow.Folders.cs`, ADR-0019 |
| Crop, mirror, rotate and resize for a whole image with its masks, texts, guides and selection | `src/BitBrush.Core/DocumentTransforms.cs` |
| Selection mask with the five combine modes | `src/BitBrush.Core/SelectionMask.cs` |
| Resampling with 7 algorithms | `src/BitBrush.Core/Resampler.cs`, `ResamplingAlgorithm` in `BlendModes.cs` |
| Colour quantisation: median cut over a 5-bit histogram, Floyd–Steinberg error diffusion, integer-only | `src/BitBrush.Core/Quantizer.cs`, ADR-0016 |
| Effects: 70 effect classes across 10 categories with a typed, auto-generated property dialog, full-resolution live preview on the canvas, a compact Paint.NET-style settings column (angle dial, click-to-place point picker, per-setting reset), dedicated Curves (Luminosity/RGB, free control points) and Levels (input/output histograms, per-channel points) editors, off-thread cancellable render, and one history step per apply (the preview result is reused, not re-rendered) | `src/BitBrush.Imaging/` (~112 KB, 5 files), `EffectDialog`, `MainWindow.Effects.cs` |
| 17 adjustments on the Adjustments menu, 53 effects on the Effects menu, split by `IsAdjustment` (ADR-0012) | `EffectRegistry`, `docs/design/decisions.md:144` |
| Undo/redo: LZ4-compressed rectangle patches, full-layer snapshots, whole-document captures, bounded stack with jump-to-step, disk spill to `~/.cache/BitBrushLX/history` and reload on undo/redo | `src/BitBrush.History/`, ADR-0009 |
| 19 tools over a UI-agnostic `PointerInput`; brush with 8 tips plus own ones, symmetry, gradient (7 types × 3 repeat modes), 16 shape families, text that stays editable, moving with skew, distortion and perspective, snapping to guides | `src/BitBrush.Tools/` |
| 12 registered file types; exact managed PNG and BMP codecs; baseline TIFF; managed TGA and DDS; Skia-backed JPEG and WebP; icons with several sizes in one file; GIF with LZW, single pictures and animations | `src/BitBrush.IO/`, `FileType.cs` (120 lines) |
| Per-row PNG filter selection by smallest sum of absolute residuals, compressed in parallel blocks | `PngCodec` in `LosslessCodecs.cs`, ADR-0014 |
| Color profiles converted to sRGB on load; DPI kept in PNG, JPEG, TIFF and BMP; photo information (EXIF) kept in PNG, JPEG and WebP, on request without the place | `SkiaFileTypes.cs`, `PhotoInfo.cs` |
| GIF palette computed from each image's own pixels, one palette per frame | ADR-0016, ADR-0017 |
| Native `.bblx` container; atomic saves (sibling temp file, `FileMode.CreateNew`, flush to disk, move-with-overwrite) | `BblxFileType.cs`, `AtomicFile.cs`, ADR-0011, ADR-0004 |
| Plugin API with a collectible `AssemblyLoadContext`, dependency resolver, a Plugins window (switch on and off, add, remove), a sample plugin and interactive tool effects (`IInteractiveEffect`, host-supplied palette/canvas) | `src/BitBrush.Plugins.Abstractions/`, `src/BitBrush.Imaging/InteractiveEffectModel.cs`, `samples/BitBrush.SamplePlugin/`, ADR-0008 |
| Avalonia shell: menus, tabs, tool strip, options bar, panels, status bar, three themes, canvas zoom 1 %–3200 %, rulers, pixel grid, checkerboard | `src/BitBrush.App/`, ADR-0003 |
| Minimum-compressed PNG save option, and no save option that is not read | ADR-0013 |
| Linux packaging: `.desktop` entry, MIME association, AppImage recipe, Flatpak manifest, self-contained publish | `packaging/` |
| Error log on the computer itself, recovery copies and a message instead of a crash after an unexpected error | `Services/CrashLog.cs`, `MainWindow.Layers.cs` |
| Workflow that builds, runs all suites and checks the plugin pack on GitHub | `.github/workflows/tests.yml` |
| Autosave to `~/.cache/BitBrushLX/recovery` with reopen on next launch; XDG-correct settings with a portable sentinel | ADR-0006, ADR-0009 |

## 2. Partial

The capability exists and works, but narrower than planned. Nothing here is broken.

| # | Capability | What exists | What is narrower | Size |
|---|---|---|---|---|
| 13 | Saving at a chosen bit depth | `SaveBitDepth` (`FileType.cs:5–11`) and `SaveOptions.BitDepth` (`FileType.cs:13–19`) are declared and read | The plumbing collapses to a single boolean, so the full ladder (8/16/32-bit per channel, and per-format narrowing) is not expressible | Large |
| — | GIF writing | Pictures and animations with an adaptive palette per frame, dithering and looping | Transparency is on or off per pixel; no interlacing (ADR-0017) | Small |
| — | Text layers | One style for the whole text | No mixed styles in one text, no text box with line wrapping, no text along a path | Medium |
| — | Layer folders | They group layers and blend them as one | No mask on a folder, and no empty folders. Move Pixels moves a folder, but does not scale or turn it. Versions before folders open such files without the folders, or refuse them where the picture would differ | Medium |
| — | Photo information | EXIF is kept as a block | It cannot be viewed or edited; XMP and IPTC are not kept | Medium |
| 14 | DDS writing | Managed DDS codec writes uncompressed BGRA32 | No BC1–BC7 block compression, which is what the format is for | Large |

## 3. Missing

| # | Capability | Status |
|---|---|---|
| 14 | DDS BC1–BC7 encoding | Absent. Likely out of scope; on the same footing as the non-goals below. |
| 17 | AVIF and JPEG XL writing | Read-only. Both register only when the platform supplies a decoder, and no managed encoder is shipped (`docs/ARCHITECTURE.md`, File I/O). |
| 18 | HEIF / HEIC and JPEG XR | Absent; no suitable Linux codec is bundled. Reasonable out of scope. |
| — | `QuantizeEffect` using the Core `Quantizer` | The effect carries its own palette code that offers one algorithm. Wiring it to `Quantizer` is explicitly deferred by ADR-0016 pending its own determinism check. |

## 4. Deliberately out of scope

These are decisions not to build, not gaps. They are copied from `docs/FEATURES.md` (Explicit non-goals) so that a later reader does not count them
as debt:

- Editing in color spaces other than sRGB (profiles are converted on load), and HDR.
- Windows printing, scanner, updater and shell extension.
- Binary compatibility with other editors' plugins.
- Photoshop-only blend modes.
- 16-bit document surfaces.

## 5. Verification state

- `dotnet build BitBrushLX.slnx` — 0 warnings, 0 errors, 14 projects. Warnings are errors solution-wide
  (`Directory.Build.props`), so this is a real gate.
- `dotnet test BitBrushLX.slnx` — **867 passed, 0 failed, 0 skipped**: Core 106, Imaging 407, IO 92, Tools 141, App 121
  (2026-12-25).
- The workflow in `.github/workflows/tests.yml` has not run on GitHub yet.

## 6. Documentation discrepancies

None known. The effect counts (17 adjustments, 53 effects) are the same in all documents.

## 7. Not covered by automated tests

Whether the app actually launches and draws its window on every target desktop. The App test suite drives the real
window with stubbed drawing: commands, tools, panels and dialogs run, but nothing looks at the pixels on the screen.
