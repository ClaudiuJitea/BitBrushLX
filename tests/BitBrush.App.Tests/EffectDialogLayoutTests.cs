using Avalonia.Controls;
using BitBrush.Core;
using BitBrush.Imaging;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class EffectDialogLayoutTests
{
    /// <summary>A stand-in with Circle Text's settings: too tall for one column on an ordinary screen.</summary>
    private sealed class TallEffect : EffectBase
    {
        public TallEffect()
        {
            Add(EffectProperty.Text("Text", "Text", "Text around a circle • "));
            Add(EffectProperty.Enum("Font", "Font", 0, "DejaVu Sans", "Serif"));
            Add(EffectProperty.Int("FontSize", "Font size", 32, 6, 288, "px"));
            Add(EffectProperty.Bool("Bold", "Bold", false));
            Add(EffectProperty.Bool("Italic", "Italic", false));
            Add(EffectProperty.Color("Color", "Color", new ColorBgra(0, 0, 0, 255)));
            Add(EffectProperty.Point("Center", "Center", 0, 0, PointSpace.Centered));
            Add(EffectProperty.Int("Radius", "Radius", 150, 0, 2000, "px"));
            Add(EffectProperty.Double("ArcAngle", "Angle of arc", 360.0, 1.0, 360.0, 0.1, "°"));
            Add(EffectProperty.Angle("StartAngle", "Angle of start", 0, -180, 180));
            Add(EffectProperty.Bool("Clockwise", "Clockwise", true));
            Add(EffectProperty.Int("Adjust", "Fine adjustment", 0, -100, 100));
        }

        public override string Id => "test.tall";
        public override string Name => "Tall";
        public override string Category => "Test";
        public override void Render(EffectRenderRequest request) { }
    }

    [Theory]
    [InlineData(768)]
    [InlineData(1080)]
    public void TallEffectDialog_ShowsEveryOptionWithoutScrolling(double screenHeight)
    {
        Headless.Run(() =>
        {
            BitBrush.App.Dialogs.EffectDialog.ScreenHeightOverride = screenHeight;
            using var source = new Surface(64, 64, new ColorBgra(1, 2, 3, 255));
            var dialog = new BitBrush.App.Dialogs.EffectDialog(new TallEffect(), source, null);
            dialog.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var scroll = FindScroll(dialog)!;
            Assert.NotNull(scroll);
            Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 0.5,
                $"extent {scroll.Extent.Height} > viewport {scroll.Viewport.Height}; window {dialog.Bounds}");
            Assert.True(dialog.Bounds.Height <= screenHeight - 59, $"window {dialog.Bounds} taller than the screen");
            dialog.Close();
            BitBrush.App.Dialogs.EffectDialog.ScreenHeightOverride = null;
        });
    }

    private static ScrollViewer? FindScroll(Control c)
    {
        if (c is ScrollViewer s) return s;
        foreach (var child in Avalonia.VisualTree.VisualExtensions.GetVisualChildren(c))
            if (child is Control cc && FindScroll(cc) is { } found) return found;
        return null;
    }
}
