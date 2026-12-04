# Credits

PluginsBitBrushLX plugins are reimplementations of classic image-editor effect plugins for BitBrushLX.
The algorithms come from the original authors, credited here.

| Plugins | Original author | Terms |
|---|---|---|
| BordersNShapes, ColorMatch, CurvesPlus, Film, GradientBars, GradientBlocks, GradientGrid, GradientMapping, GridWarp, Jitter, Liquify, OutlineObject, PixelatePlus, RandomEffect, RandomShapeFill, Smudge (including its default brush image), Splatter, Stitch, Trail, Twist | Zach Walker | MIT (notice reproduced in [LICENSE](LICENSE)) |
| Blurs, ColorAccent, DropShadow, Duotones, FadeEdge, Gradient, Grid, MakeTransparent, Monochromes, ObjectAlign | Kris Vandermotten | Redistributed with the original author's permission |

## BoltBait Pack

BoltBait (http://www.boltbait.com/pdn) for the original Paint.NET effects and their settings. The
BitBrushLX port in `src/BoltBaitPack` reuses the effect names, algorithms and parameter ranges; the
Windows-only GDI+/Direct2D drawing is replaced by the pack's own raster and text helpers. See
[BOLTBAIT.md](BOLTBAIT.md).

## dpy Pack

dpy (http://paintnet.web.fc2.com/) for the original dpyplugins 8.1 Paint.NET effects and their settings. The
BitBrushLX port in `src/DpyPack` reuses the effect names, algorithms and parameter ranges; GDI+ drawing is
replaced by SkiaSharp, the text engine BitBrushLX already ships. See [DPY.md](DPY.md).
