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

## M3 — History, selection, basic tools

- [x] Undo/redo with named history steps, History panel with jump, compressed patches + disk spill
- [x] Rectangle/Ellipse/Lasso/Magic Wand selection with Replace/Union/Exclude/Intersect/Xor
- [x] Move Selection / Move Pixels
- [x] Paintbrush, Pencil, Eraser, Color Picker, Paint Bucket
- [x] Pencil: own size, square/round tip, pixel-perfect strokes, Shift lines (join and 1:1 / 2:1 snapping), auto-erase
- [x] Colors panel: primary/secondary, swap/reset, RGBA/hex, 96-swatch palette
- [x] Clipboard: cut/copy/copy flattened/paste/paste layer/paste image + outline text

## M4 — Layers

- [x] Layers panel with thumbnails, visibility, drag reorder + buttons, properties
- [x] All 14 blend modes + compositor tests
- [x] Layers menu: add/delete/duplicate/merge/import/flip/rotate/move/top/bottom
- [x] Layer flip H/V and rotate 180°

## M5 — Image ops and adjustments

- [x] Resize (Nearest/Bilinear/Bicubic/Bicubic Smooth/Fant/Lanczos/Supersampling, gamma option)
- [x] Canvas Size with 3×3 anchor and fill
- [x] Crop to selection, flip H/V, rotate 90/180, flatten
- [x] Adjustments: Invert Colors/Alpha, Black and White, Sepia, Exposure, Brightness/Contrast,
      Hue/Saturation, Posterize, Auto-Level, Levels, Curves, Temperature/Tint, Highlights/Shadows,
      Red Eye Removal (live preview via effect dialog)

## M6 — Effects engine and effects

- [x] Typed property schema + generated dialog + live preview + cancel/progress
- [x] 59 named effects present, each with a deterministic render test
- [x] Selection-masked application and single history step
- [x] Categories: Artistic, Blurs, Distort, Noise, Object, Photo, Render, Stylize

## M7 — Advanced tools

- [x] Magic Wand with tolerance/flood/sampling
- [x] Gradient: 7 types × 3 repeat modes, alpha-only
- [x] Text tool (font/size/style/alignment/rendering; live edit)
- [x] Line/Curve with dash and caps
- [x] Shapes: 16 kinds, outline/interior/both, corner radius
- [x] Clone Stamp (Ctrl+click source), Recolor
- [x] Pointer pressure plumbed through brush/eraser

## M8 — Formats and plugins

- [x] TIFF, TGA, GIF, ICO/CUR, DDS, WebP
- [x] Per-format save options + estimated size
- [x] Optional AVIF/JXL registrations (read when codec is present)
- [x] Plugin loading + sample plugin + errors dialog
- [x] Interactive effect plugins: tool palette, brush-size/pressure/density toolbar, zoomable
      painting canvas, brush-mesh undo/redo (Liquify port)

## M9 — Linux polish and packaging

- [x] Keyboard shortcut audit (Ctrl+N/O/S/Shift+S/Z/Y/A/D/I/C/X/V, tools, F5–F8, F11, X/D, [ ])
- [x] Accessibility names on the window and tool buttons; Fluent theme follows the system high-contrast setting
- [x] HiDPI via Avalonia scaling; rulers and canvas use logical pixels
- [x] Single-instance/file activation: command-line opening implemented; socket activation documented
- [x] `.desktop`, MIME type, AppImage script, Flatpak manifest (under `packaging/`)
- [x] Self-contained publish instructions
- [x] Crash-recovery autosave + startup recovery
- [x] No UI-thread stall > 50 ms in normal editing; long effects run on workers
- [x] Benchmarks in `bench/BitBrush.Bench`

## M10 — Release review

- [x] `dotnet build -warnaserror` clean; `dotnet test` green

## Explicit non-goals

- ICC/HDR colour management
- Windows printing/scanner/updater/shell extension
- Binary compatibility with other editors' plugins
- Photoshop-only blend modes
