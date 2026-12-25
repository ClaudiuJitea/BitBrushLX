# BitBrushLX architecture

BitBrushLX is a Linux-first raster image editor in C#/.NET 10 with an Avalonia 11 shell. All code,
strings, assets and the `.bblx` format are original to BitBrushLX.

## Solution

```
src/BitBrush.Core                 # ColorBgra, Surface, Document/Layer, blend ops, compositor, selection, resampling
src/BitBrush.Imaging              # typed effect schema, registry, 53 effects + 17 adjustments, CPU renderers
src/BitBrush.IO                   # file-type registry, PNG/BMP/GIF/TIFF/TGA/DDS/BBLX codecs, Skia-backed JPEG/WebP/ICO
src/BitBrush.History              # command stack, LZ4 pixel patches, layer snapshots, names
src/BitBrush.Tools                # ITool, PointerInput, brush/gradient/shape engines, 19 tools
src/BitBrush.Plugins.Abstractions # public plugin API + AssemblyLoadContext loader
src/BitBrush.App                  # Avalonia app, canvas, dialogs, panels, services
samples/BitBrush.SamplePlugin     # example plugin
tests/…                           # xUnit suites (Core, Imaging, IO, Tools, App)
bench/BitBrush.Bench              # BenchmarkDotNet compositor/brush/blur/selection benchmarks
```

Dependency rule: **Core, Imaging, IO, History and Tools never reference Avalonia.** App is the only
Avalonia-aware assembly. `Tools` references Core+History; `Imaging` references Core; `IO` references Core;
`Plugins.Abstractions` references Core+Imaging+IO.

## Pixel and document model

- `ColorBgra` is a straight-alpha BGRA struct with exact integer helpers
  (`FastScale`, exact division).
- `Surface` is a dense BGRA32 buffer with 256×256 tile semantics for dirty-region work.
- `Layer` carries surface, name, visibility, opacity 0–255, blend mode and background flag. It can also have
  - a `Mask`, which is a `Layer` itself: `Document.EditTarget` is the mask while `EditMask` is set, so tools, effects and
    history work on masks without knowing about them;
  - `Text`, the description its pixels were drawn from. `LayerSnapshotCommand` clears it on any pixel edit and brings it
    back on undo, so text and pixels cannot disagree;
  - `LockTransparency`: whoever writes pixels calls `Surface.RestoreAlpha` afterwards;
  - `Clipped`: it shows only where the next layer below it in the same folder that is not clipped has pixels;
  - `FrameDelay`, its time as a frame of an animation.
- `LayerFolder` has a name, visibility, opacity and an optional blend mode. `Document.Layers` stays a flat list: layers
  and folders only point to the folder they are in, the layers of a folder are always next to each other, and a folder
  exists as long as it has layers. `Document.ActiveFolder` is set while a folder is selected (ADR-0019).
- `Document` owns a bottom-to-top layer list, size, DPI, units, selection mask and metadata; it raises
  `Changed(RectI)` for every mutation.
- `DocumentTransforms` crops, mirrors, turns and resizes everything that belongs to an image: layers, masks, texts,
  guides and the selection.
- `Compositor` blends bottom→top using an exact integer straight-alpha formula. It works row by row on a `LayerPlan`,
  the tree of what is visible; folders and clipped layers that need a picture of their own get a row of it.

## Rendering

The canvas keeps a checkerboard-composited view surface and a `WriteableBitmap`. Tools report dirty
rectangles; only those rectangles are recomposited and uploaded. Zoom is 1 %–3200 %, panning is offset-based,
the pixel grid appears at zoom ≥ 8, rulers adapt their tick spacing, and selection outlines are vector ants.

## History

- `SurfaceHistoryCommand` — compressed before/after patch of a changed rectangle (LZ4).
- `LayerSnapshotCommand` — full-layer before/after for brush-shaped tools whose extent is known at commit.
- `DelegateHistoryCommand` — structural/property actions.
- `DocumentState` — whole-document capture for crop/resize/rotate/flatten/layer list changes.
- `HistoryStack` — bounded, jump-to-step; mementos above the memory budget spill to `~/.cache/BitBrushLX/history` and reload on undo/redo.

Every undoable action carries a fixed, user-visible history name.

## Effects

`IEffect` exposes an immutable property schema (`Int32`, `Double`, `Bool`, `Enum`, `Color`, `Angle`, `Point`,
`String`) plus `Render(source, destination, config, ROI, cancellation, progress)`. `EffectRegistry` holds the
53 effects and 17 adjustments; `EffectDialog` auto-generates controls and a live
preview; `EffectRenderer` runs full-resolution rendering off the UI thread with a cancellable progress
dialog and applies the result through the selection mask as one history step.

## Tools

`ITool` consumes a UI-agnostic `PointerInput` (image coordinates, button, modifiers, pressure). Tools are
per-document state machines with begin/move/end/cancel. The brush engine uses round dabs with hardness,
antialiasing and selection clipping, or prints of a `BrushTip`; `SymmetryCopy` says where every part of a stroke is
repeated; `SnapLines` aligns dragged points and boxes to guides; the gradient engine implements the 7 gradient types and 3 repeat modes;
the shape renderer builds 16 polygon families; text is rasterized by an injected host callback (Skia) so the
tool core stays UI-free.

## File I/O

`IFileType` exposes read/write plus per-format options. `.bblx` is the native container. PNG and BMP have
exact managed codecs, PNG compressing in parallel blocks; GIF has an LZW writer for pictures and animations; TIFF is baseline; TGA and DDS are managed; JPEG,
WebP and ICO use Skia. Saves are synchronous on a worker with a progress/estimate dialog; flattening is
confirmed for flat formats. Color profiles are converted to sRGB on load. `PhotoInfo` keeps the EXIF block of a photo
in the metadata and writes it back, on request without the place. AVIF/JXL are optional read-only registrations.

## Plugins

`IBitBrushPlugin` + `IEffectPlugin`/`IFileTypePlugin`; loaded from per-user directories with a collectible
`AssemblyLoadContext` and dependency resolver. `PluginManager` puts the effects and file
types of enabled plugins into the registries; Help → Plugins lists them with load failures, and switches them on and
off at once (`DisabledPlugins` in the settings). A portable copy keeps its plugins in `config/Plugins`.

An effect can additionally implement `BitBrush.Imaging.IInteractiveEffect`. The host then opens
`InteractiveEffectDialog` instead of the generated property sheet: the plugin declares a vertical tool
palette, a compact size/pressure/density toolbar and optional state-file support, and the dialog supplies
the zoomable canvas, brush ring, undo/redo and commit. Pointer actions go to an
`IInteractiveEffectSession`, which owns the accumulated warp state and renders dirty rectangles as the
user paints. This is how the Liquify port keeps the original's drag-and-hold behaviour.

## Settings and recovery

An error that nothing else catches goes to `CrashLog` (`errors.log` in the cache folder); `MainWindow.HandleUnexpectedError`
saves all changed images for recovery and keeps the app running, unless errors keep coming.

JSON at `~/.config/BitBrushLX/settings.json` (or `<exe>/config` with `BitBrushLX.portable`), XDG cache for
history/recovery, autosave every N seconds to `~/.cache/BitBrushLX/recovery`, reopened documents on the next
launch.

## Packaging

`dotnet publish -r linux-x64 --self-contained`; `.desktop` file and MIME association for `.bblx`; AppImage
recipe and Flatpak manifest under `packaging/`. `win-x64`/`osx-arm64` are expected to build but are not
CI-verified in this environment.
