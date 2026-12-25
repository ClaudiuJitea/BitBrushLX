# BitBrushLX feature checklist

Living checklist. A box is checked only when the implementation exists **and** its tests pass.

## M1 — Skeleton

- [x] Solution with all projects and test suites
- [x] Main window shell: menus, tabs, tool strip, options bar, panels, status bar
- [x] Theme switching (Dark/Light/Default) persisted
- [x] Settings JSON + portable sentinel
- [x] Check for updates against GitHub releases (Help menu; optional once-a-day startup check, skip a version)

## M2 — Core, canvas, I/O

- [x] `Surface`, `ColorBgra`, `Document`, layers
- [x] Exact 14-mode compositor + golden tests
- [x] Canvas: zoom 1 %–3200 %, pan, checkerboard, pixel grid, rulers, tabs
- [x] New/Open/Save for PNG/JPEG/BMP/`.bblx` (+ GIF/TIFF/TGA/WebP/DDS/ICO)
- [x] Image tabs with dirty marker and close
- [x] Guides dragged out of the rulers, snapping to guides and to the edges and center of the image

## M3 — History, selection, basic tools

- [x] Undo/redo with named history steps, History panel with jump, compressed patches (changed area only) + disk spill
- [x] Undoing back to the saved step clears the unsaved mark; selecting, zooming and picking colors never set it
- [x] Rectangle/Ellipse/Lasso/Magic Wand selection with Replace/Union/Exclude/Intersect/Xor
- [x] Rectangle and ellipse selections with a fixed ratio or a fixed size
- [x] Select menu: expand, contract, border, feather (with live preview), select layer pixels
- [x] Move Selection / Move Pixels, with arrow-key nudging (1 px, Shift 10 px)
- [x] Paintbrush, Pencil, Eraser, Color Picker (live, optional return to the previous tool), Paint Bucket; Alt+click picks a color with any paint tool
- [x] Paintbrush and eraser: smoothing for steady strokes, Shift+click for a straight line from the last stroke
- [x] Brush tips for paintbrush and eraser: 7 built in, own tips from a picture or selection, angle and spacing
- [x] Symmetry for paintbrush, eraser and pencil: left/right, top/bottom, quarters, 2 to 32 parts around the center
- [x] Move Pixels: resize, rotate, skew, distort, perspective
- [x] Pencil: own size, square/round tip, pixel-perfect strokes, Shift lines (join and 1:1 / 2:1 snapping), auto-erase
- [x] Colors panel: primary/secondary, swap/reset, RGBA/hex, editable swatches
- [x] Palettes: open and save GIMP (.gpl), Paint.NET (.txt) and hex lists
- [x] Clipboard: cut/copy/copy flattened/paste/paste layer/paste image + outline text

## M4 — Layers

- [x] Layers panel with thumbnails, visibility, blend mode and opacity controls, drag reorder with a drop line + buttons, properties
- [x] All 14 blend modes + compositor tests
- [x] Layers menu: add/delete/duplicate/merge/import/flip/rotate/move/top/bottom
- [x] Layer flip H/V and rotate 180°
- [x] Layer masks: from the selection, show or hide everything; paint, invert, apply, delete; every tool and effect works on them
- [x] Lock transparency
- [x] Layer folders, nested: group, ungroup, open and close, drag layers in and out, move the picture of a whole folder; visibility, opacity and blend mode (or pass through); duplicate, merge, delete, flip and rotate as one
- [x] Clip to Layer Below
- [x] Several layers selected at once for grouping, merging, deleting and dragging
- [x] Layer Via Copy; paste and import arrive as a movable, scalable layer

## M5 — Image ops and adjustments

- [x] Resize (Adaptive/Lanczos/Bicubic/Bicubic Smooth/Fant/Bilinear/Nearest, gamma option); Adaptive averages areas when shrinking and interpolates when enlarging
- [x] Canvas Size with 3×3 anchor and fill
- [x] Crop to selection, flip H/V, rotate 90/180, flatten
- [x] Adjustments: Invert Colors/Alpha, Black and White, Sepia, Exposure, Brightness/Contrast,
      Hue/Saturation, Posterize, Auto-Level, Levels, Curves, Temperature/Tint, Highlights/Shadows,
      Vibrance, Channel Mixer, Threshold, Red Eye Removal (live preview via effect dialog)

## M6 — Effects engine and effects

- [x] Typed property schema + generated dialog + live preview + cancel/progress
- [x] 70 named effects present, each with a deterministic render test
- [x] Selection-masked application and single history step; editing is held back while an effect renders
- [x] Menus grouped by task (`EffectMenuLayout.cs`): Blur, Sharpen and Repair, Photo, Artistic, Stylize, Pixelate and Dither,
      Distort, Paint-On Tools, Object, Selection Edge, Align and Flip, Mask and Alpha, Render, Fill and Pattern, Text
- [x] Find Command (Ctrl+E) over every menu command and effect
- [x] High Pass, Chromatic Aberration, Tilt-Shift

## M7 — Advanced tools

- [x] Magic Wand with tolerance/flood/sampling
- [x] Gradient: 7 types × 3 repeat modes, opacity, alpha-only; both ends stay adjustable until applied
- [x] Text tool (font/size/style/alignment/rendering; live edit); text layers can be edited again, also after moving, rotating or evenly resizing them
- [x] Line/Curve with dash, caps, opacity and blend mode
- [x] Shapes: 16 kinds, outline/interior/both, corner radius, opacity and blend mode
- [x] Clone Stamp (Ctrl+click source; aligned, all layers), Recolor
- [x] Pointer pressure plumbed through brush/eraser

## M8 — Formats and plugins

- [x] TIFF, TGA, GIF, ICO/CUR, DDS, WebP
- [x] Animated GIF: opens and saves with a layer per frame, frame times, looping and a preview
- [x] Color profiles are converted to sRGB on load; DPI and photo information are kept (without the place, or none, if you choose so)
- [x] EXIF orientation on load; transparency in 32-bit BMP and GIF; 24-bit PNG/BMP flattened on white
- [x] Per-format save options + estimated size
- [x] Optional AVIF/JXL registrations (read when codec is present)
- [x] Icons with several sizes in one file
- [x] Plugin loading + sample plugin; Plugins window with search, on/off switches, add, remove and load errors
- [x] Interactive effect plugins: tool palette, brush-size/pressure/density toolbar, zoomable
      painting canvas, brush-mesh undo/redo (Liquify port)

## M9 — Linux polish and packaging

- [x] Keyboard shortcut audit (Ctrl+N/O/S/Shift+S/Z/Y/A/D/I/C/X/V, tools, F5–F8, F11, X/D, [ ])
- [x] Accessibility names on the window and tool buttons; Fluent theme follows the system high-contrast setting
- [x] HiDPI via Avalonia scaling; rulers and canvas use logical pixels
- [x] Single-instance/file activation: command-line opening implemented; socket activation documented
- [x] `.desktop`, MIME type, AppImage script, Flatpak manifest (under `packaging/`)
- [x] Self-contained publish instructions
- [x] Crash-recovery autosave (one file per image, written in the background) + startup recovery; old undo files are cleared
- [x] Error log with recovery of the open images after an unexpected error (Help > Error Log)
- [x] GitHub Actions workflow that builds, runs all test suites and checks the plugin pack
- [x] No UI-thread stall > 50 ms in normal editing; long effects run on workers
- [x] Benchmarks in `bench/BitBrush.Bench`

## M10 — Release review

- [x] `dotnet build -warnaserror` clean; `dotnet test` green

## Explicit non-goals

- Editing in color spaces other than sRGB, HDR
- Windows printing/scanner/updater/shell extension
- Binary compatibility with other editors' plugins
- Photoshop-only blend modes
