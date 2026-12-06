using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace BitBrush.App.Controls;

/// <summary>
/// The tool options bar: one line of options, left to right. Options past the right edge are not drawn;
/// <see cref="FirstHidden"/> says where the cut falls, so the window can offer those behind an overflow button.
/// A divider is never left dangling at the end of the line.
/// </summary>
public sealed class OptionsBarPanel : Panel
{
    public const double Spacing = 8;

    /// <summary>Index of the first child that did not fit; equal to the child count when all fit.</summary>
    public int FirstHidden { get; private set; }

    /// <summary>Raised after an arrange that moved <see cref="FirstHidden"/>.</summary>
    public event Action? OverflowChanged;

    private int _arrangedCount;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        int visible = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (!child.IsVisible) continue;
            width += child.DesiredSize.Width + (visible++ > 0 ? Spacing : 0);
            height = Math.Max(height, child.DesiredSize.Height);
        }
        // Ask for no more than is offered: whatever does not fit is cut, not scrolled.
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Children;
        // Find the cut: the first child whose right edge passes the bar's width.
        int cut = children.Count;
        double x = 0;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible) continue;
            double right = x + child.DesiredSize.Width;
            if (right > finalSize.Width + 0.5) { cut = i; break; }
            x = right + Spacing;
        }
        // A divider just before the cut would end the line on a bar of its own: cut before it.
        while (cut < children.Count && cut > 0 && IsDivider(children[cut - 1])) cut--;

        x = 0;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (i >= cut || !child.IsVisible)
            {
                child.Arrange(new Rect(-10000, 0, 0, 0));
                continue;
            }
            var size = child.DesiredSize;
            double y = child.VerticalAlignment switch
            {
                VerticalAlignment.Top => 0,
                VerticalAlignment.Bottom => finalSize.Height - size.Height,
                VerticalAlignment.Stretch => 0,
                _ => (finalSize.Height - size.Height) / 2,
            };
            double h = child.VerticalAlignment == VerticalAlignment.Stretch ? finalSize.Height : size.Height;
            child.Arrange(new Rect(x, y, size.Width, h));
            x += size.Width + Spacing;
        }
        // Whether anything is hidden depends on the count too: a new tool can have exactly as many options as
        // the old one's cut.
        if (cut != FirstHidden || children.Count != _arrangedCount)
        {
            FirstHidden = cut;
            _arrangedCount = children.Count;
            OverflowChanged?.Invoke();
        }
        return finalSize;
    }

    public static bool IsDivider(Control c) => c is Border b && b.Classes.Contains("divider-v");
}
