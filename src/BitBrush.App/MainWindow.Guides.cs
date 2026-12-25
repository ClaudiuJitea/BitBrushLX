using Avalonia;
using Avalonia.Interactivity;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Tools;

namespace BitBrush.App;

/// <summary>Guides dragged out of the rulers, aligning to them, and the axes of symmetric painting.</summary>
public sealed partial class MainWindow
{
    private const double SnapDistance = 6; // on screen
    private Guide? _movedGuide;
    private bool _guideIsNew;
    private IReadOnlyList<Guide> _guidesBefore = Array.Empty<Guide>();

    private void InitializeGuides()
    {
        var s = App.Settings;
        GuidesMenu.IsChecked = Canvas.ShowGuides = s.ShowGuides;
        SnapGuidesMenu.IsChecked = s.SnapToGuides;
        SnapImageMenu.IsChecked = s.SnapToImage;
        Canvas.SymmetryAxes = () => _active is { ActiveTool: PaintBrushTool or EraserTool or PencilTool } vm
            ? SymmetryCopy.Axes(_options, vm.Document.Width, vm.Document.Height)
            : Array.Empty<(double, double, double, double)>();
        foreach (var ruler in new[] { HRuler, VRuler })
        {
            ruler.GuidePressed += p => BeginGuide(ruler, p);
            ruler.GuideMoved += p => MoveGuide(p);
            ruler.GuideReleased += () => EndGuide();
        }
    }

    /// <summary>What dragged points and boxes are aligned to at the moment.</summary>
    private SnapLines? CurrentSnapLines(DocumentVm vm)
    {
        var s = App.Settings;
        var document = vm.Document;
        List<double> x = new(), y = new();
        if (s.SnapToGuides && s.ShowGuides)
            foreach (var guide in document.Guides) (guide.Vertical ? x : y).Add(guide.Position);
        if (s.SnapToImage)
        {
            x.AddRange(new[] { 0, document.Width / 2.0, document.Width });
            y.AddRange(new[] { 0, document.Height / 2.0, document.Height });
        }
        return Canvas.Snap = x.Count + y.Count == 0 ? null : new SnapLines(x, y, SnapDistance / Canvas.Zoom);
    }

    /// <summary>A press on a ruler takes hold of the guide whose mark is there, or pulls out a new one parallel to the ruler.</summary>
    private void BeginGuide(RulerControl ruler, Point at)
    {
        if (_active is null) return;
        FinalizePendingTool();
        _guidesBefore = _active.Document.Guides;
        bool top = ruler.Orientation == RulerOrientation.Horizontal;
        var (x, y) = Canvas.ScreenToImage(at.X, at.Y);
        double pointer = top ? x : y;
        _movedGuide = Canvas.ShowGuides
            ? _guidesBefore.Where(g => g.Vertical == top && Math.Abs(g.Position - pointer) * Canvas.Zoom <= 5).Cast<Guide?>().MinBy(g => Math.Abs(g!.Value.Position - pointer))
            : null;
        _guideIsNew = _movedGuide is null;
        if (_movedGuide is { } held) { _guidesBefore = _active.Document.Guides; _heldGuide = held; }
        else _heldGuide = new Guide(!top, -1);
    }

    private Guide _heldGuide;

    private void MoveGuide(Point at)
    {
        if (_active is null) return;
        var document = _active.Document;
        var (x, y) = Canvas.ScreenToImage(at.X, at.Y);
        double position = Math.Round(_heldGuide.Vertical ? x : y);
        bool inside = position >= 0 && position <= (_heldGuide.Vertical ? document.Width : document.Height)
            // A new guide exists once the pointer has left the ruler.
            && (!_guideIsNew || (_heldGuide.Vertical ? at.X >= 0 : at.Y >= 0));
        var others = _guidesBefore.ToList();
        if (_movedGuide is { } old) others.Remove(old);
        if (inside) others.Add(new Guide(_heldGuide.Vertical, position));
        if (!Canvas.ShowGuides) { GuidesMenu.IsChecked = true; Guides_Click(null, new RoutedEventArgs()); }
        document.Guides = others;
        StatusMessage.Text = inside ? $"Guide at {(_heldGuide.Vertical ? "X" : "Y")} {position:0} px. Drag it off the image to remove it." : "Guide removed.";
        Canvas.InvalidateVisual();
        HRuler.InvalidateVisual();
        VRuler.InvalidateVisual();
    }

    private void EndGuide()
    {
        if (_active is not { } vm) return;
        var after = vm.Document.Guides;
        vm.Document.Guides = _guidesBefore;
        _movedGuide = null;
        SetGuides(vm, after, _guideIsNew ? "Add Guide" : "Move Guide");
    }

    private void SetGuides(DocumentVm vm, IReadOnlyList<Guide> after, string name)
    {
        var before = vm.Document.Guides;
        if (before.SequenceEqual(after)) return;
        void Show(IReadOnlyList<Guide> guides)
        {
            vm.Document.Guides = guides;
            Canvas.InvalidateVisual();
            UpdateRulers();
        }
        vm.History.Push(new DelegateHistoryCommand(name, () => Show(before), () => Show(after)));
        Show(after);
        OnDocumentEdited(vm, RectI.Empty);
    }

    private async void NewGuide_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is not { } vm) return;
        var dialog = new GuideDialog(vm.Document.Width, vm.Document.Height);
        if (!await dialog.ShowDialog<bool>(this) || _active != vm) return;
        if (!Canvas.ShowGuides) { GuidesMenu.IsChecked = true; Guides_Click(sender, e); }
        SetGuides(vm, vm.Document.Guides.Append(dialog.Guide).Distinct().ToList(), "Add Guide");
    }

    private void CenterGuides_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is not { } vm) return;
        if (!Canvas.ShowGuides) { GuidesMenu.IsChecked = true; Guides_Click(sender, e); }
        SetGuides(vm, vm.Document.Guides.Append(new Guide(true, vm.Document.Width / 2.0)).Append(new Guide(false, vm.Document.Height / 2.0)).Distinct().ToList(), "Add Guide");
    }

    private void ClearGuides_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is { } vm) SetGuides(vm, Array.Empty<Guide>(), "Clear Guides");
    }

    private void Guides_Click(object? sender, RoutedEventArgs e)
    {
        App.Settings.ShowGuides = Canvas.ShowGuides = HRuler.ShowGuides = VRuler.ShowGuides = GuidesMenu.IsChecked;
        App.SettingsService.Save(App.Settings);
        Canvas.InvalidateVisual();
        UpdateRulers();
    }

    private void Snapping_Click(object? sender, RoutedEventArgs e)
    {
        App.Settings.SnapToGuides = SnapGuidesMenu.IsChecked;
        App.Settings.SnapToImage = SnapImageMenu.IsChecked;
        App.SettingsService.Save(App.Settings);
    }
}
