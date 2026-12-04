# Effect dialog audit against the originals

December 2026. Every effect dialog was compared with the original it was ported from, where a source
could be read. The shared effect dialog now follows Paint.NET's property-based layout: a settings column
with a reset arrow per setting, angle dials, a click-to-place point picker, colour wheels, unlabelled rows
that continue the setting above, and settings that grey out when another setting makes them irrelevant
(`EffectProperty.EnabledIf` / `DisabledIf`, Paint.NET's read-only-bound rules).

## Sources

| Effects | Source | Verified |
|---|---|---|
| Built-in adjustments and effects | Paint.NET documentation (paint.net/doc/latest, the Adjustments and Effects submenu pages, Curves, Levels) | Control kinds where the docs name them, labels, Randomize buttons, enable relationships |
| Gradient Grid, Gradient Bars, Borders N' Shapes, Trail | pyrochild's published source (github.com/bsneeze), `OnCreatePropertyCollection` / `OnCreateConfigUI` | Exact control types, captions, rules |
| Curves+, Gradient Mapping, Liquify, Smudge, Grid Warp | pyrochild's published source | Custom windows; already ported as custom editors |
| BoltBait pack | No per-plugin documentation reachable (boltbait.com has no plugin pages, the Paint.NET forum refuses automated reads) | CodeLab conventions only: colours as colour wheels, reseed integers as Randomize buttons |
| Vandermotten ports, Film, Jitter, Stitch, others | Not reachable | Reseed integers as buttons only |

## Changed

* Built-ins: angles edited with the angle dial (Motion Blur, Radial Blur, Fragment Blur rotation, Tile
  Reflection, Rotate/Zoom, Straighten); every random seed is a Randomize button; Morphology lists Mode first
  and greys Height while Linked; Halftone greys Black Generation in Monochrome; Waves enables Lobes only for
  the Radial pattern; Clouds colours start from the palette; labels follow the docs (Edge Behavior,
  Roughness, Color Saturation, Shadow Radius, Only Draw Shadow, Blurring, Coarseness, Size, Offset).
* Curves: Luminosity / RGB transfer maps with free control points. Levels: input and output histograms,
  black/gray/white point sliders, per-channel R/G/B editing.
* Gradient Grid: one Range caption over two sliders, colour wheels, Offset as a pan control, line colour
  enabled only with Lines. Gradient Bars: colour wheels, uncaptioned angle dial. Borders N' Shapes: colour
  wheel, angle dials for the sweeps, the original's four enable rules.
* BoltBait pack: colour wheels; Flames' Randomize is a button. Stitch: Randomize is a button.

## Still different from the originals

* Auto-Level, Black and White, Invert Colors and Invert Alpha have settings here; in Paint.NET they apply
  at once with no dialog.
* Clouds has no Clouds / Colors tabs (the dialog has no tabs).
* Motion Blur has no Edge Behavior; Turbulence's Noise is a slider, not Paint.NET's Turbulence / Fractal Sum
  choice. These are effect differences, not dialog ones.
* BoltBait custom-window plugins (Hue / Saturation+, Black and White+, Color Balance, Photo Adjustments,
  Object and Selection tools) could not be compared: no screenshot or description could be read.
