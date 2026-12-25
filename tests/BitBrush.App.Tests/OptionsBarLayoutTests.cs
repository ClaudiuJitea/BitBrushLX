using Avalonia.Controls;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class OptionsBarLayoutTests
{
    private static readonly string[] ToolIds =
    {
        "rect-select", "ellipse-select", "lasso-select", "magic-wand", "move-pixels", "move-selection",
        "paintbrush", "pencil", "eraser", "paint-bucket", "gradient", "color-picker", "clone-stamp",
        "recolor", "text", "line-curve", "shapes", "zoom", "pan",
    };

    [Theory]
    [InlineData(1000)]
    [InlineData(2100)] // The headless stand-in font is wider than the real one, where the longest bar needs about 1700.
    public void ToolOptions_StayOnOneLine_AndOverflowBehindTheMoreButton(double windowWidth)
    {
        Headless.Run(() =>
        {
            var window = new MainWindow { Width = windowWidth, Height = 700 };
            window.Show();
            var activate = typeof(MainWindow).GetMethod("ActivateTool",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var bar = window.FindControl<BitBrush.App.Controls.OptionsBarPanel>("OptionsBar")!;
            var more = window.FindControl<Button>("OptionsOverflowButton")!;
            bool anyOverflow = false;
            foreach (var id in ToolIds)
            {
                activate.Invoke(window, new object[] { id });
                for (int pass = 0; pass < 3; pass++)
                {
                    window.UpdateLayout();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }
                // One line: the bar is no taller than its tallest option.
                double tallest = bar.Children.Max(c => c.DesiredSize.Height);
                Assert.True(bar.Bounds.Height <= tallest + 0.5, $"{id}: bar {bar.Bounds.Height} tall, options {tallest}");
                for (int i = 0; i < bar.Children.Count; i++)
                {
                    var child = bar.Children[i];
                    if (i < bar.FirstHidden)
                        Assert.True(child.Bounds.Right <= bar.Bounds.Width + 0.5, $"{id}: option {i} ends at {child.Bounds.Right} of {bar.Bounds.Width}");
                    else
                        Assert.True(child.Bounds.Right <= 0, $"{id}: hidden option {i} is drawn");
                }
                bool overflow = bar.FirstHidden < bar.Children.Count;
                anyOverflow |= overflow;
                Assert.Equal(overflow, more.IsVisible);
                // A divider never ends the visible line.
                if (overflow && bar.FirstHidden > 0)
                    Assert.False(BitBrush.App.Controls.OptionsBarPanel.IsDivider(bar.Children[bar.FirstHidden - 1]), $"{id}: line ends on a divider");
            }
            // The narrow window really exercises the overflow; the wide one shows everything for every tool.
            Assert.Equal(windowWidth < 1500, anyOverflow);
            window.Close();
        });
    }

    [Theory]
    [InlineData("shapes")]
    [InlineData("line-curve")]
    public void ShapeBlendAndOpacity_AreSeparateFromTheBrush(string toolId)
    {
        Headless.Run(() =>
        {
            const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var window = new MainWindow { Width = 1900, Height = 700 };
            window.Show();
            var options = (BitBrush.Tools.ToolOptions)typeof(MainWindow).GetField("_options", Private)!.GetValue(window)!;
            var activate = typeof(MainWindow).GetMethod("ActivateTool", Private)!;
            var bar = window.FindControl<BitBrush.App.Controls.OptionsBarPanel>("OptionsBar")!;
            options.BlendMode = BitBrush.Core.LayerBlendMode.Difference;
            options.Opacity = 100;

            activate.Invoke(window, new object[] { toolId });
            var groups = bar.Children.OfType<StackPanel>().ToList();
            StackPanel Group(string label) => groups.Single(g => g.Children.OfType<TextBlock>().Any(t => t.Text == label));
            var blend = Group("Blend").Children.OfType<ComboBox>().Single();
            Assert.Equal("Normal", blend.SelectedItem);
            Assert.Contains(Group("Opacity").Children.OfType<TextBlock>(), t => t.Text == "100%");

            blend.SelectedItem = "Multiply";
            Assert.Equal(BitBrush.Core.LayerBlendMode.Multiply, options.ShapeBlendMode);
            Assert.Equal(BitBrush.Core.LayerBlendMode.Difference, options.BlendMode);
            Assert.Equal(100, options.Opacity);
            // Let queued layout work finish: it must not run on a closed window.
            for (int pass = 0; pass < 3; pass++)
            {
                window.UpdateLayout();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            window.Close();
        });
    }

    [Fact]
    public void MoreButton_LendsHiddenOptionsToItsFlyout_AndGivesThemBack()
    {
        Headless.Run(() =>
        {
            var window = new MainWindow { Width = 1000, Height = 700 };
            window.Show();
            typeof(MainWindow).GetMethod("ActivateTool",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window, new object[] { "paint-bucket" });
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var bar = window.FindControl<BitBrush.App.Controls.OptionsBarPanel>("OptionsBar")!;
            var more = window.FindControl<Button>("OptionsOverflowButton")!;
            var panel = window.FindControl<StackPanel>("OptionsOverflowPanel")!;
            var before = bar.Children.ToList();
            int first = bar.FirstHidden;
            Assert.True(first < before.Count);

            var flyout = (Avalonia.Controls.Flyout)more.Flyout!;
            flyout.ShowAt(more);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(first, bar.Children.Count);
            Assert.Equal(before.Skip(first).Count(c => !BitBrush.App.Controls.OptionsBarPanel.IsDivider(c)), panel.Children.Count);
            Assert.True(more.IsVisible);

            flyout.Hide();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Empty(panel.Children);
            Assert.Equal(before, bar.Children.ToList());
            window.Close();
        });
    }
}
