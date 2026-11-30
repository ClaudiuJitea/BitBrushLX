# Third-party components

BitBrushLX ships only permissively licensed dependencies.

| Component | Version | Licence | Use |
|---|---|---|---|
| Avalonia | 11.3.12 | MIT | UI framework, windowing, X11/Wayland |
| Avalonia.Desktop / Fluent / Fonts.Inter | 11.3.12 | MIT | desktop lifetime, theme, font |
| SkiaSharp (+ Linux native assets) | 2.88.9 | MIT | raster codecs, text rasterization, optional GPU |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | observable view models |
| K4os.Compression.LZ4 | 1.3.8 | MIT | history patch compression |
| Microsoft.Extensions.DependencyInjection | 10.0.0 | MIT | composition root |
| Tmds.DBus.Protocol | 0.21.3 | MIT | transitive (Avalonia FreeDesktop); pinned to patched release |
| xUnit | 2.9.2 | Apache-2.0 | tests |
| BenchmarkDotNet | 0.15.8 | MIT | benchmarks |

## Fonts

The UI asks for the `Inter` font family; Avalonia falls back to the platform default when unavailable.
No font files are bundled.

## Icons and artwork

All icons are Unicode glyphs or original shapes drawn by the app. No third-party `.ico`, logo, theme bitmap
or palette file is included. The 96-swatch palette is generated from HSL values.
