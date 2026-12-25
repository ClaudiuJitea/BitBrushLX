using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using PluginsBitBrushLX.Liquify;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class DragScrubTests
{
    private static Point CenterOf(Control control, TopLevel top) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top)!.Value;

    private static void Drag(Window window, Point from, double dx, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left, modifiers);
        for (int i = 1; i <= 10; i++)
        {
            window.MouseMove(new Point(from.X + dx * i / 10, from.Y), modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        window.MouseUp(new Point(from.X + dx, from.Y), MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Stepper_DragRightIncreasesAndLeftDecreases()
    {
        Headless.Run(() =>
        {
            var stepper = new StudioNumberStepper(10, 1, 100);
            var window = new Window { Width = 300, Height = 100, Content = stepper };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var input = stepper.GetVisualDescendants().OfType<TextBox>().First();
            var center = CenterOf(input, window);

            Drag(window, center, 20);
            Assert.Equal(20, stepper.Value);   // 2 px per step
            Assert.False(input.IsKeyboardFocusWithin, "a drag must not enter text editing");

            Drag(window, center, -10);
            Assert.Equal(15, stepper.Value);

            Drag(window, center, 4, RawInputModifiers.Shift);
            Assert.Equal(35, stepper.Value);   // Shift: ten times faster

            Drag(window, center, 1000);
            Assert.Equal(100, stepper.Value);  // clamped
            Drag(window, center, -4);
            Assert.Equal(98, stepper.Value);   // reversing at the limit responds at once
            window.Close();
        });
    }

    [Fact]
    public void Stepper_ClickWithoutDragFocusesForTyping()
    {
        Headless.Run(() =>
        {
            var stepper = new StudioNumberStepper(10, 1, 100);
            var window = new Window { Width = 300, Height = 100, Content = stepper };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var input = stepper.GetVisualDescendants().OfType<TextBox>().First();
            var center = CenterOf(input, window);

            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.True(input.IsKeyboardFocusWithin);
            Assert.Equal(10, stepper.Value);
            Assert.Equal("10", input.SelectedText);
            window.Close();
        });
    }

    [Fact]
    public void Stepper_StillScrubsWhenADialogFocusedIt_ButNotWhileTyping()
    {
        Headless.Run(() =>
        {
            var stepper = new StudioNumberStepper(10, 1, 100);
            var window = new Window { Width = 300, Height = 100, Content = stepper };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var input = stepper.GetVisualDescendants().OfType<TextBox>().First();
            input.Focus();
            input.SelectAll();
            Drag(window, CenterOf(input, window), 20);
            Assert.Equal(20, stepper.Value);

            window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
            Drag(window, CenterOf(input, window), 20);
            Assert.Equal(20, stepper.Value);
            window.Close();
        });
    }

    [Fact]
    public void InteractiveDialog_DraggingTheSizeBoxChangesTheBrushSize()
    {
        Headless.Run(() =>
        {
            using var source = new Surface(64, 64);
            var dialog = new InteractiveEffectDialog(new LiquifyEffect(), source, null);
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var sizeBox = (TextBox)typeof(InteractiveEffectDialog)
                .GetField("_sizeBox", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(dialog)!;
            int before = int.Parse(sizeBox.Text!);

            Drag(dialog, CenterOf(sizeBox, dialog), 20);
            Assert.Equal(before + 10, int.Parse(sizeBox.Text!));
            dialog.Close();
        });
    }
}
