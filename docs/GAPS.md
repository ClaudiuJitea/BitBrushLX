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
| Straight-alpha BGRA32 pixel type with exact integer helpers (`FastScale`, exact division) | `src/BitBrush.Core/ColorBgra.cs` (4438 B) |
| Dense BGRA32 surface with 256×256 tile semantics for dirty-region work | `src/BitBrush.Core/Surface.cs` (6916 B) |
| Document and layer model: bottom-to-top layer list, name, visibility, opacity 0–255, blend mode, background flag, `Changed(RectI)` on every mutation | `src/BitBrush.Core/Document.cs` (10892 B) |
| All 14 blend modes, and the integer straight-alpha compositor with its exact division | `src/BitBrush.Core/BlendModes.cs` (5490 B), `BlendOps.cs` (4279 B) |
| Selection mask with the five combine modes | `src/BitBrush.Core/SelectionMask.cs` (19983 B) |
| Resampling with 7 algorithms | `src/BitBrush.Core/Resampler.cs` (11506 B), `ResamplingAlgorithm` in `BlendModes.cs` |
| Colour quantisation: median cut over a 5-bit histogram, Floyd–Steinberg error diffusion, integer-only | `src/BitBrush.Core/Quantizer.cs` (13756 B, 439 lines), ADR-0016 |
| Effects: 64 effect classes across 10 categories with a typed, auto-generated property dialog, full-resolution live preview on the canvas and in a composited thumbnail, off-thread cancellable render, and one history step per apply (the preview result is reused, not re-rendered) | `src/BitBrush.Imaging/` (~112 KB, 5 files), `EffectDialog`, `MainWindow.Effects.cs` |
| 14 adjustments on the Adjustments menu, 50 effects on the Effects menu, split by `IsAdjustment` (ADR-0012) | `EffectRegistry`, `docs/design/decisions.md:144` |
| Undo/redo: LZ4-compressed rectangle patches, full-layer snapshots, whole-document captures, bounded stack with jump-to-step, disk spill to `~/.cache/BitBrushLX/history` and reload on undo/redo | `src/BitBrush.History/`, ADR-0009 |
| 19 tools over a UI-agnostic `PointerInput`; brush, gradient (7 types × 3 repeat modes) and 16 shape families | `src/BitBrush.Tools/` |
| 12 registered file types; exact managed PNG and BMP codecs; baseline TIFF; managed TGA and DDS; Skia-backed JPEG, WebP, ICO; single-frame GIF with LZW | `src/BitBrush.IO/`, `FileType.cs` (120 lines) |
| Per-row PNG filter selection by smallest sum of absolute residuals | `LosslessCodecs.cs` (`PngCodec.Filter` at 94, `TryRead` at 134), ADR-0014 |
| GIF palette computed from each image's own pixels, index 0 reserved black, padded to 256 so the `0xF7` flag stays truthful | ADR-0016 |
| Native `.bblx` container; atomic saves (sibling temp file, `FileMode.CreateNew`, flush to disk, move-with-overwrite) | `BblxFileType.cs`, `AtomicFile.cs` (2425 B), ADR-0011, ADR-0004 |
| Plugin API with a collectible `AssemblyLoadContext`, dependency resolver, a sample plugin and interactive tool effects (`IInteractiveEffect`, host-supplied palette/canvas) | `src/BitBrush.Plugins.Abstractions/`, `src/BitBrush.Imaging/InteractiveEffectModel.cs`, `samples/BitBrush.SamplePlugin/`, ADR-0008 |
| Avalonia shell: menus, tabs, tool strip, options bar, panels, status bar, three themes, canvas zoom 1 %–3200 %, rulers, pixel grid, checkerboard | `src/BitBrush.App/`, ADR-0003 |
| Minimum-compressed PNG save option, and no save option that is not read | ADR-0013 |
| Linux packaging: `.desktop` entry, MIME association, AppImage recipe, Flatpak manifest, self-contained publish | `packaging/` |
| Autosave to `~/.cache/BitBrushLX/recovery` with reopen on next launch; XDG-correct settings with a portable sentinel | ADR-0006, ADR-0009 |

## 2. Partial

The capability exists and works, but narrower than planned. Nothing here is broken.

| # | Capability | What exists | What is narrower | Size |
|---|---|---|---|---|
| 13 | Saving at a chosen bit depth | `SaveBitDepth` (`FileType.cs:5–11`) and `SaveOptions.BitDepth` (`FileType.cs:13–19`) are declared and read | The plumbing collapses to a single boolean, so the full ladder (8/16/32-bit per channel, and per-format narrowing) is not expressible | Large |
| 16 | ICO / CUR writing | ICO is registered and read/written through Skia (`SkiaFileTypes.cs`) | A saved icon holds a single image; multi-size icons are not yet written | Small |
| — | GIF writing | Single-frame LZW writer with an adaptive 256-colour palette and dithering | No multi-frame animation, no Graphic Control Extension (so partial transparency flattens to black), no local colour table, no interlacing; `GifFileType.Write` accepts `SaveOptions` and ignores them. All four are recorded as limitations in ADR-0016 | Medium |
| 11 | Curves and Levels | Both are present and preview live. Curves has an interactive transfer-curve graph with an input luminosity histogram (`Controls/CurveEditor.cs`) | Curves exposes five control points at fixed input levels; points cannot yet be added or removed anywhere. Levels still uses the shared generic dialog with no histogram (ADR-0005) | Medium |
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

- ICC colour management and HDR.
- Windows printing, scanner, updater and shell extension.
- Binary compatibility with other editors' plugins.
- Photoshop-only blend modes.
- 16-bit document surfaces.

## 5. Verification state

- `dotnet build -warnaserror` — 0 warnings, 0 errors, 15 projects. Warnings are errors solution-wide
  (`Directory.Build.props`), so this is a real gate.
- `dotnet test` — **524 passed, 0 failed, 0 skipped**: Core 60, Imaging 371, IO 30, Tools 26, App 37.

## 6. Documentation discrepancies noticed while writing this

Recorded rather than silently corrected, because each is a wording question and none is a functional gap.

- **"59 effects" vs 64 effect classes.** `docs/FEATURES.md` (M6) and `docs/ARCHITECTURE.md` (Solution, and
  Effects) both say 59. Our own census of effect classes is 64, so both documents probably understate
  the app; nothing was changed.
- **`docs/ARCHITECTURE.md` still describes GIF as a "single-frame LZW writer".** True, and it is a fair
  one-line summary, but it predates the adaptive palette. ADR-0016 is the fuller statement.

## 7. Not covered by automated tests

Whether the app actually launches and draws its window on every target desktop; the App test suite covers
shell construction only.
