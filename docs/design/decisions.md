# Design decisions (ADRs)

Each ADR records: context, the chosen Linux/Avalonia behaviour, and the test or artifact that pins it.

## ADR-0001 — sRGB working space, no OS colour management

**Context.** Display colour management (HDR/WCG, ICC profiles) is platform-specific; the Windows imaging and
colour-management APIs do not exist on Linux and there is no portable equivalent in the Avalonia stack.

**Decision.** BitBrushLX works in 8-bit sRGB and does not apply ICC transforms. Document DPI/units are kept
for print-size display only. Colour-profile dialogs are not shipped.

**Pinned by.** `tests/BitBrush.Core.Tests/BlendTests.cs` (integer sRGB composition).

## ADR-0002 — Selection coverage and tolerance mapping

**Context.** BitBrushLX exposes `SelectionRenderingQuality` (Aliased=1, HighQualityAntialiased=4) and a
0..100 tolerance for wand/bucket. Both need a concrete coverage and distance model.

**Decision.** Use 4×4 supersampling for antialiased selections and analytic coverage for rectangles.
Tolerance 0..100 maps quadratically to a Euclidean BGRA distance: `d ≤ (t/100)² · √(4·255²)` (510).
A linear map (used originally, with a 441.67 cap) made the default 50% match half the colour space, so the
Magic Wand leaked along anti-aliased edges into unrelated regions; the quadratic curve gives ≈128 at 50%.
Premultiplied and straight alpha comparison modes are both supported.

**Pinned by.** `SelectionTests.Rectangle_UnionAndIntersect`, `SelectionTests.FloodFill_RespectsTolerance`,
`ToolTests.SelectionClip_LimitsPainting`.

## ADR-0003 — Canvas rendering and checkerboard

**Context.** The canvas must render portably on X11 and Wayland without Direct2D or another GPU-specific
API; checkerboard brightness is a setting.

**Decision.** Composite on the CPU into a dense BGRA surface, upload dirty rectangles to an Avalonia
`WriteableBitmap`, and draw it with a single scaled `DrawImage`. The checkerboard is composited under the
layers at 8 px cells using colours derived from the brightness setting. Marching ants are vector geometry
with an animated dash offset.

**Pinned by.** `CanvasControl` render path, `Compositor` tests, `EffectTests` (masking).

## ADR-0004 — `.bblx` native document container

**Context.** BitBrushLX needs a layered native document format that is simple, inspectable and lossless.

**Decision.** `.bblx` is a zip with `document.json` (version, size, DPI, unit, layer list, blend/opacity/
visibility, metadata), `layers/NNNN.png` (exact straight-alpha PNG) and `thumbnail.png`. Unknown versions
are rejected. Non-`.bblx` saves flatten.

**Pinned by.** `RoundTripTests.Bblx_PreservesLayersAndProperties`.

## ADR-0005 — Effects are CPU algorithm families, not shader ports

**Context.** GPU shader pipelines (D2D1/HLSL) are not portable to Linux, and effects must be deterministic
so they can be golden-tested.

**Decision.** Each effect has a fixed name, category, property names/types/defaults/ranges and
semantic class (blur, distort, stylize, render, …) and is reimplemented as deterministic CPU code. Quality
parameters map to sample counts. Curves/Levels use the generated property dialog instead of their custom
histogram dialogs. `Rotate/Zoom` and `Straighten` accept sampling modes but currently sample bilinearly.

**Pinned by.** `EffectTests.Effect_RendersAndIsDeterministic` (all 60+ effects), property-schema tests, and the golden-image tests.

## ADR-0006 — XDG settings, portable sentinel, recovery

**Context.** Settings, caches and crash recovery need Linux-native locations; the Windows registry and
`%LocalAppData%` conventions do not apply.

**Decision.** Settings live in `~/.config/BitBrushLX/settings.json` (XDG), or `<exe>/config` when a
`BitBrushLX.portable` sentinel exists. History spill and recovery autosaves live under
`~/.cache/BitBrushLX`. Recovery files are written every N seconds and offered for reopening at startup.

**Pinned by.** `ServiceTests.AppSettings_RoundTripsJson`, `SettingsService` paths, `MainWindow.CheckRecovery`.

## ADR-0007 — Linux input, portals and HiDPI

**Context.** Pen input, file dialogs, HiDPI and desktop integration must work on X11 and Wayland without
Windows Ink, Win32 dialogs, DWM or shell extensions.

**Decision.** Use Avalonia input with pointer pressure, `StorageProvider` for portal-backed file dialogs,
`RenderScaling` for HiDPI, and drag-and-drop. Single-instance activation through a Unix socket is planned
but not yet required; command-line file opening is supported. Full-screen is F11.

**Pinned by.** `MainWindow` input wiring.

## ADR-0008 — Plugin API and loading

**Context.** A plug-in ABI tied to the app's internal assemblies would freeze those internals and make every
refactor a compatibility break.

**Decision.** Publish an original API (`IBitBrushPlugin`, `IEffectPlugin`, `IFileTypePlugin`) and load
assemblies from `~/.local/share/BitBrushLX/Effects` and `/FileTypes` with a collectible
`AssemblyLoadContext` and dependency resolver. Plugin failures are reported, never fatal.

**Pinned by.** `PluginTests.SamplePlugin_ExposesEffect`, `PluginTests.PluginLoader_MissingDirectoryIsNotAnError`,
`samples/BitBrush.SamplePlugin`.

## ADR-0009 — History storage and spill

**Context.** Undo history for large images must stay within a memory budget without making undo slow.

**Decision.** Store compressed before/after patches for pixel edits and whole-document snapshots for
structural edits. Stack bounded at 200 steps/256 MB; when the budget is exceeded, large mementos are compressed to
`~/.cache/BitBrushLX/history` and transparently reloaded on undo/redo. History directories are removed on
clean shutdown.

**Pinned by.** `ToolTests.PaintBrush_ChangesPixelsAndIsUndoable`, `HistorySpillTests.LargeSnapshot_SpillsToDiskAndUndoRestores`.

## ADR-0011 — Atomic file saves

**Context.** The interactive save path wrote straight to the destination stream: `File.Create(path)` truncates
the existing file before a single new byte lands, so a crash, a full disk or an encoder failure destroyed the
previous image. The same shape
existed in the uncalled `ImageIO.Save` (`FileType.cs`); the third `File.Create`, the autosave writer, targets a
freshly named `recovery-<guid>.bblx` and so can destroy nothing.

**Decision.** `BitBrush.IO.AtomicFile.Write(string path, Action<Stream> writeBody)` writes to a sibling
temporary file (`path + ".tmp-" + Guid.NewGuid().ToString("N")`), opens it with `FileMode.CreateNew`, calls
`stream.Flush(flushToDisk: true)`, then `File.Move(tempPath, path, overwrite: true)` — a same-filesystem
`rename(2)`, atomic on Linux. On any failure it deletes the temporary file and rethrows, so the caller's
existing `catch (Exception ex)` still reports the error and the original file is untouched. Because the rename
replaces the destination's inode, the saved file takes the temporary file's permissions (0644 minus the umask)
and a fresh modification time. No new package and no Avalonia reference — the `IO` → `Core` rule holds.

**Pinned by.** `AtomicSaveTests.Write_CreatesTheFileAndLeavesNoTemporarySibling`,
`AtomicSaveTests.Write_WhenTheWriterThrows_LeavesTheOriginalFileUntouched`,
`AtomicSaveTests.Write_ReplacesAnExistingFileWithoutLeavingOldBytesBehind`,
`AtomicSaveTests.Write_ThroughARealCodec_RoundTripsThroughDisk`.

## ADR-0012 — Effect category tags drive the Effects submenus

**Context.** Effects are placed either on the Adjustments menu or in a named submenu of the Effects menu.
BitBrushLX models this with two independent members: `IsAdjustment` chooses between the Adjustments and the Effects menu,
and `Category` only chooses a submenu inside Effects, matched against the `categoryOrder` array in
`MainWindow.BuildDynamicMenus`. Because the two are independent, re-tagging one of the fourteen
adjustments would be invisible — it is filtered out before the category loop ever sees it.

**Decision.** `Category` is BitBrushLX's own submenu grouping. `"Color"` joins `categoryOrder` between `"Blurs"` and `"Distort"`, keeping the array
alphabetical with `"Effects"` last as a catch-all. The two colour-reduction and dithering effects,
`Ordered Dither` and `Quantize / Dither`, move from `"Stylize"` to `"Color"`, so that submenu drops from
seven entries to five and stays non-empty. The fourteen colour-ish adjustments — Invert Colors, Black
and White, Sepia, Posterize, Hue/Saturation, Curves, Levels, Exposure, Brightness/Contrast,
Temperature/Tint, Auto Level, Highlights/Shadows and Red Eye Removal — deliberately stay under
Adjustments, so the change stays minimal.
`EffectRegistry.Categories` is computed with `Distinct()` and needs no edit; it currently has no callers.
Tags must match `categoryOrder`'s casing, because the fallback loop that catches unlisted categories
compares case-sensitively.

**Pinned by.** `EffectTests.Effect_RendersAndIsDeterministic`, which renders every registered effect
twice and compares the hashes, so a re-tagged effect must still render identically, and
`EffectTests.Registry_ContainsEveryEffectName`, which looks both effects up by display name and
would fail if either were renamed or dropped from the registry.

## ADR-0013 — A save option exists only if a codec reads it

**Context.** `SaveOptions` carried four members: `Quality`, `Lossless`, `BitDepth` and a `bool Compress`
defaulting to `true`. Only the first three reached an encoder. `Compress` was read by nothing at all: the
PNG writer already compresses its IDAT stream at `CompressionLevel.Optimal`, BMP and TGA are uncompressed by
definition, and the save dialog never bound a control to it - the only other mention in the tree, a
`Compress = opts.Compress` line inside the size-estimate snapshot, copied the property onto itself. Its
visible neighbour is a checkbox whose label reads "Lossless compression", which is how the dead property
came to look wired up. A dead knob on a public type is worse than no knob: it invites a caller to set a
value the app will silently ignore, and it obliges every future codec either to honour it or to go on
ignoring it quietly. No test, sample, benchmark or plug-in-abstraction source set or read the property, so
its removal could not change behaviour.

**Decision.** Delete `SaveOptions.Compress`. `SaveOptions` now has exactly one member per real choice:
`Quality`, `Lossless`, `BitDepth` and the per-format escape hatch `FormatSpecific`. The save dialog keeps
its three working controls - the quality slider, the "Lossless compression" checkbox honoured by JPEG and
WebP, and the 24-bit/32-bit transparency choice - and each is still read by the codec that honours it. A
PNG compression control is deliberately not added: the zlib stream is already at `Optimal`, so a toggle
could only ever make files larger. The real PNG size lever is per-row filtering, which the writer does not
do yet; that is recorded as the next file-format gap rather than smuggled into this change. The lesson
carries to future additions: an option is added when a codec that reads it is added, not before.

**Pinned by.** `SaveOptionsDialog_ConstructsForAllWritableFileTypes` builds the dialog for every writable
file type from the same `SaveOptions` instance the codecs receive, so the type and its four members stay in
step with the formats the app claims to write; `RoundTripTests` and
`Write_ThroughARealCodec_RoundTripsThroughDisk` then save and reload each format through a plain
`new SaveOptions()`, which fails if any codec depends on a setting that no longer exists.

## ADR-0014 — Every PNG row is filtered by the smallest residual

**Context.** `PngCodec.Write` emitted filter type 0 ("none") on every row of every PNG it wrote. Row
filters exist to replace each byte with its difference from a left, upper or upper-left neighbour, so
gently varying pixels become small numbers that compress far better; this is where most of a mature
editor's smaller PNG files come from. Everything the app saves as PNG went through this one writer: the
general PNG file type, the layer images and thumbnail inside a `.bblx`, and the intermediate PNG inside an
ICO. The decode side was never the problem: `TryRead` already reconstructed filters 0 to 4 and treated
anything else as 0, and the class's own doc comment already promised "filter 0-4". The encoder was the
half that had not been written. ADR-0013 named per-row filtering as the real size lever, and deliberately
left the save dialog alone while doing so.

**Decision.** The writer now tries all five filters on every row and keeps the one whose filtered bytes
have the smallest sum of absolute values, each byte read as a signed residual from -128 to 127. That is
the standard heuristic: small residuals are what the deflate stage compresses best. It runs always, with
no user option, because ADR-0013 fixed the rule that an option exists only when a codec reads it, and this
one needs none. The decoder is untouched and `Write`'s signature is unchanged, so its four call sites
needed no edit. The cost is one extra linear pass over the row for each filter tried, paid once per save.

**Pinned by.** `Write_ThenTryRead_RoundTripsEveryPixel`, `Write_ThenTryRead_RoundTripsAFlatImage`,
`Write_PutsAFilterTypeByteOnEveryRow`, `Write_CompressesBetterThanTheUnfilteredStream`,
`Write_IsDeterministic` and `RoundTripTests`.

## ADR-0015 — The Quantize algorithm choice is fixed, not a setting

**Context.** `QuantizeEffect` declared three properties: an `Algorithm` drop-down offering Octree, Median
Cut and Uniform, a `ColorCount` integer and a `Dither` flag. Only the last two were ever read — `Render`
never looked at `Algorithm`, so all three choices produced byte-identical output while the dialog promised
a choice the effect did not have. The property was simply never wired up.

**Decision.** The drop-down now offers the single algorithm the effect actually performs, Octree, which
was already the first entry and therefore the default. Nothing else about the effect changes:
`ColorCount` and `Dither` keep their defaults and their ranges, and every rendered picture is identical to
before. The other two algorithms are not implemented, because an adaptive palette quantiser is exactly the
piece GIF saving still needs (gap #15), and that one must live in `BitBrush.Core` where `BitBrush.IO` can
reach it — writing it twice would be the worse outcome. When that quantiser lands this menu can grow back.
The condition for a setting to appear is the one ADR-0013 sets for save options: it exists only if code
reads it.

**Pinned by.** `Effect_RendersAndIsDeterministic`, which renders the effect twice and compares the surface
pixel hashes, and `Registry_ContainsEveryEffectName`, which matches effects by display name and so
still finds `Quantize / Dither`.

## ADR-0016 — The GIF palette is computed from the image

**Context.** `GifCodec.Write` built its colour table with a private `BuildPalette()` that took no
arguments and never looked at the surface it was about to encode. Every GIF this editor saved therefore
carried the same 256 entries: a fixed 6×6×6 cube of the values 0, 51, 102, 153, 204 and 255 in indices
1–216, greys in 217–255 that no pixel could ever be mapped to, and black in 0. Choosing the index used
`c.R * 5 / 255`, which truncates, so a channel value in 0–50 became 0, 51–101 became 51, and so on: a
colour between two grid steps was snapped to the step below and could land up to 50 levels out. Nothing
was dithered, and a pixel below half alpha became black because no Graphic Control Extension is written.
Flat-colour screenshots came out close to right, which is why the defect survived — the palette was only
visibly wrong for pictures holding colours the cube could not name. Nothing under `tests/` mentioned GIF
at all.

**Decision.** `GifCodec.Write` now asks `BitBrush.Core.Quantizer` for a palette built from the surface it
is about to encode, and spends indices 1–255 on it, keeping 0 reserved for black so the existing
below-half-alpha behaviour stays byte-identical. The quantiser histograms the picture into 5-bit buckets,
keeps exact colour sums per bucket so averages are not skewed by rounding, then median-cuts the occupied
buckets: repeatedly halve the box scoring highest on population × colour range, splitting its widest
channel at the population midpoint. Entries are ordered by pixel count and then by channel value, so the
same picture always yields the same table. Indices are chosen with Floyd–Steinberg error diffusion in
integer sixteenths — on by default, because a 256-colour format has no other way to spend a gradient —
behind a 16-bit nearest-colour cache keyed by the same 5-bit bucket. The table written to the file and the
table used to pick indices are one array, so they cannot drift.

The quantiser sits in `BitBrush.Core` because `BitBrush.IO` references `BitBrush.Core` and nothing else,
so `QuantizeEffect.BuildPalette` in `BitBrush.Imaging` was out of reach; a second quantiser inside `IO`
would have been the worse outcome. ADR-0015 recorded that the Quantize algorithm drop-down "can grow
back" once a shared adaptive quantiser existed. That quantiser now exists, but wiring it into
`QuantizeEffect` would change what the effect renders, and a change to rendered output needs its own
determinism and golden check before it ships. It is left as a follow-up rather than folded into a fix
that is meant to leave every effect's output untouched.

Limitations recorded rather than fixed: writing is single-frame, so an animated GIF loses its animation;
no Graphic Control Extension is emitted, so partial transparency still flattens to black instead of
becoming see-through; no local colour table and no interlacing; `GifFileType.Write` still ignores
`SaveOptions`. The LZW encoder bumps its code size on `>` where some encoders use `>=`; round trips at
32×32 and 4×4 decode correctly through Skia, but that path is untested above small image sizes.

**Pinned by.** `Gif_AdaptivePalette_ReproducesFlatColoursTheCubeCouldNotExpress`, which saves four flat
colours the old cube could not express and requires each back within 2 levels per channel after a save and
a decode through a second, independent decoder; `Gif_StreamKeepsItsHeaderAndTrailer` and
`Gif_PixelBelowAlphaThreshold_DecodesAsBlack`, which hold the file framing and the reserved index-0
behaviour still; and `Gif_WriteIsDeterministic`, which saves one picture twice and requires identical
bytes.

## ADR-0017 — A GIF can hold one picture or an animation

**Status.** Accepted. Replaces the limitations recorded in ADR-0016 on frames, transparency and options.

**Context.** Opening an animated GIF used to show its first frame only, and saving it destroyed the animation.

**Decision.** A file with several frames opens as one layer per frame, each a complete picture with its time in
`Layer.FrameDelay`. Saving asks whether the visible layers are one picture or frames; frames are the default when
the layers have times. Every frame gets a palette of its own from the quantiser. When no pixel is transparent, only
the rectangle that differs from the frame before is written.

**Limits.** Pixels are either opaque or transparent, and there is no interlacing. Images above 256 million pixels in
all frames together are cut off with a notice, as every frame is held in memory.

**Pinned by.** `AnimationTests` in `PhotoInfoTests.cs`, and `GifOptions_OfferAnAnimation_AndChooseItForFrames`.

## ADR-0018 — Text layers remember their text, not the other way round

**Status.** Accepted.

**Context.** Text became pixels as soon as it was applied, so a typing mistake meant starting again.

**Decision.** A text layer is an ordinary layer whose pixels happen to match `Layer.Text`. Everything that draws or
saves layers uses the pixels, so files look the same on a computer without the font. Any edit of the pixels drops the
text, and undo restores it. Moving, turning and evenly resizing change the description along with the pixels; what a
description cannot express, such as mirroring or skewing, leaves pixels.

**Pinned by.** `TransformedText_ReopensInTheSamePlace`, `History_RestoresEveryStepExactly_AfterRandomEditing`.

## ADR-0019 — Folders are labels on a flat layer list

**Status.** Accepted.

**Context.** Tools, effects, history, file formats and plugins all address layers by their place in `Document.Layers`.
Making that a tree would have changed every one of them, and the plugin interface with them.

**Decision.** The list stays flat, and layers and folders point to the folder they are in. `Document` keeps the layers of
a folder next to each other and drops a folder with its last layer, so there is no order to store for empty ones. A new
folder passes its layers through: grouping never changes the picture. With a blend mode, less than full opacity, or a
layer clipped to it, its layers are first drawn on their own and then blended as one. While a folder is selected, what
changes pixels refuses with a hint instead of guessing a layer; moving, mirroring, copying and merging take all of it.

The native format stores the folders next to the layers. The version number rises only when an older version would show
a different picture (masks, clipping, hidden, faded or blended folders), so that it refuses those files.

**Limits.** No masks on folders and no empty folders.

**Pinned by.** `ThePicture_MatchesAPlainReference_ForAnyMixOfFoldersMasksAndClipping`, `FolderFileTests`,
`History_RestoresEveryStepExactly_AfterRandomEditing`, `RowsAreDraggedIntoAndOutOfFolders_WithTheMouse`.
