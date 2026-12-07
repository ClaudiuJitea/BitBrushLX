using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.Core;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class CanvasPlacementTests
{
    private static T Field<T>(object o, string name)
        => (T)o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o)!;

    private static MainWindow ShowWindow()
    {
        var window = new MainWindow { Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [Fact]
    public void Canvas_RestsInTheTopLeftCornerByDefault_AndCentresWhenAsked()
    {
        Headless.Run(() =>
        {
            var window = ShowWindow();
            var canvas = Field<CanvasControl>(window, "Canvas");
            Assert.True(canvas.AnchorTopLeft);
            canvas.ZoomToWindow();
            Assert.Equal(CanvasControl.ViewMargin, canvas.OffsetX);
            Assert.Equal(CanvasControl.ViewMargin, canvas.OffsetY);

            // Zoomed out so the image fits with room to spare: centring moves it away from the corner.
            canvas.SetZoom(0.25);
            canvas.AnchorTopLeft = false;
            canvas.ApplyPlacement();
            Assert.True(canvas.OffsetX > CanvasControl.ViewMargin);
            Assert.True(canvas.OffsetY > CanvasControl.ViewMargin);

            canvas.AnchorTopLeft = true;
            canvas.ApplyPlacement();
            Assert.Equal(CanvasControl.ViewMargin, canvas.OffsetX);
            Assert.Equal(CanvasControl.ViewMargin, canvas.OffsetY);
            window.Close();
        });
    }

    [Fact]
    public void NewImageDialog_StartsFromTheSettingsDefaults()
    {
        Headless.Run(() =>
        {
            var s = App.Settings;
            var saved = (s.NewImageWidth, s.NewImageHeight, s.NewImageDpi, s.NewImageBackground);
            try
            {
                s.NewImageWidth = 1920;
                s.NewImageHeight = 1080;
                s.NewImageDpi = 300;
                s.NewImageBackground = "Transparent";
                var dialog = new BitBrush.App.Dialogs.NewImageDialog();
                Assert.Equal(1920, dialog.ImageWidth);
                Assert.Equal(1080, dialog.ImageHeight);
                Assert.Equal(300, dialog.Dpi);
                Assert.Equal(1, dialog.BackgroundIndex);
                dialog.Close();
            }
            finally
            {
                (s.NewImageWidth, s.NewImageHeight, s.NewImageDpi, s.NewImageBackground) = saved;
            }
        });
    }

    [Fact]
    public void StartupImage_FollowsTheNewImageDefaults()
    {
        Headless.Run(() =>
        {
            var s = App.Settings;
            var saved = (s.NewImageWidth, s.NewImageHeight, s.NewImageDpi, s.NewImageBackground);
            try
            {
                s.NewImageWidth = 640;
                s.NewImageHeight = 360;
                s.NewImageDpi = 150;
                s.NewImageBackground = "Transparent";
                var window = new MainWindow();
                var doc = Field<DocumentVm>(window, "_active").Document;
                Assert.Equal(640, doc.Width);
                Assert.Equal(360, doc.Height);
                Assert.Equal(150, doc.Dpi);
                Assert.Equal(0, doc.Layers[0].Surface[10, 10].A);
                window.Close();
            }
            finally
            {
                (s.NewImageWidth, s.NewImageHeight, s.NewImageDpi, s.NewImageBackground) = saved;
            }
        });
    }
}
