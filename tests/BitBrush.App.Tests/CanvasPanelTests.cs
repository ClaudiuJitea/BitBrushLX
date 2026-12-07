using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.Core;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class CanvasPanelTests
{
    private static T Field<T>(object o, string name)
        => (T)o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o)!;

    private static object? Invoke(object o, string name, params object?[] args)
        => o.GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(o, args);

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
    public void CanvasPanel_ResizesTheImageAsOneHistoryStep()
    {
        Headless.Run(() =>
        {
            var window = ShowWindow();
            var vm = Field<DocumentVm>(window, "_active");
            var doc = vm.Document;
            int steps = vm.History.Items.Count;
            Assert.Equal(doc.Width, Field<StudioNumberStepper>(window, "_canvasWidth").Value);

            Field<StudioNumberStepper>(window, "_canvasWidth").Value = 321;
            Invoke(window, "OnCanvasSizeEdited", true);
            Field<StudioNumberStepper>(window, "_canvasHeight").Value = 123;
            Invoke(window, "OnCanvasSizeEdited", false);
            Assert.Equal(steps, vm.History.Items.Count); // Nothing applies until the pause.

            Invoke(window, "ApplyCanvasPanelSize");
            Assert.Equal(321, doc.Width);
            Assert.Equal(123, doc.Height);
            Assert.Equal(steps + 1, vm.History.Items.Count);
            window.Close();
        });
    }

    [Fact]
    public void CanvasPanel_LinkedRatioFollowsTheOtherSide()
    {
        Headless.Run(() =>
        {
            var window = ShowWindow();
            var doc = Field<DocumentVm>(window, "_active").Document;
            int w0 = doc.Width, h0 = doc.Height;
            Field<ToggleButton>(window, "_canvasLinkRatio").IsChecked = true;
            var width = Field<StudioNumberStepper>(window, "_canvasWidth");
            width.Value = w0 * 2;
            Invoke(window, "OnCanvasSizeEdited", true);
            Assert.Equal(h0 * 2, Field<StudioNumberStepper>(window, "_canvasHeight").Value);
            window.Close();
        });
    }

    [Fact]
    public void CanvasPanel_BottomRightAnchorAddsSpaceOnTheTopAndLeft()
    {
        Headless.Run(() =>
        {
            var window = ShowWindow();
            var doc = Field<DocumentVm>(window, "_active").Document;
            doc.Layers[0].Surface[0, 0] = new ColorBgra(0, 0, 255, 255);
            int w0 = doc.Width, h0 = doc.Height;
            Invoke(window, "SelectCanvasAnchor", 8);
            Field<StudioNumberStepper>(window, "_canvasWidth").Value = w0 + 10;
            Field<StudioNumberStepper>(window, "_canvasHeight").Value = h0 + 20;
            Invoke(window, "OnCanvasSizeEdited", true);
            Invoke(window, "ApplyCanvasPanelSize");
            Assert.Equal(new ColorBgra(0, 0, 255, 255), doc.Layers[0].Surface[10, 20]);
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
}
