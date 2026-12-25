using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.IO;
using BitBrush.Tools;

namespace BitBrush.App;

/// <summary>Brush tips and symmetry in the options bar.</summary>
public sealed partial class MainWindow
{
    private sealed record TipItem(string Id, string Name, Bitmap? Preview);

    private readonly BrushTipStore _tips = new(Path.Combine(App.SettingsService.ConfigDirectory, "Brushes"));
    private readonly Dictionary<string, Bitmap> _tipPreviews = new();

    private bool UsesTip => _tips.Find(_options.BrushTip) is not null;

    private Bitmap TipPreview(string id, bool light)
    {
        string key = $"{id}|{light}";
        if (_tipPreviews.TryGetValue(key, out var preview)) return preview;
        var color = light ? new ColorBgra(40, 30, 30, 255) : new ColorBgra(235, 230, 230, 255);
        using var picture = _tips.Find(id) is { } tip ? tip.ToSurface(color) : RoundTip(color);
        using var small = Resampler.Resample(picture, 48, 48, ResamplingAlgorithm.SuperSampling);
        // Fine hairs and dots all but vanish at this size: make the strongest part of every tip fully visible.
        int strongest = Math.Max(1, small.Pixels.Max(c => (int)c.A));
        for (int i = 0; i < small.Pixels.Length; i++)
            small.Pixels[i] = color.WithAlpha((byte)Math.Min(255, Math.Sqrt(small.Pixels[i].A / (double)strongest) * 255));
        return _tipPreviews[key] = BitmapHelper.ToWriteableBitmap(small);
    }

    private static Surface RoundTip(ColorBgra color)
    {
        var picture = new Surface(96, 96);
        for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
                picture[x, y] = color.WithAlpha((byte)Math.Clamp((46 - Math.Sqrt((x - 47.5) * (x - 47.5) + (y - 47.5) * (y - 47.5))) * 128, 0, 255));
        return picture;
    }

    private void AddTipOption()
    {
        AddOptionDivider();
        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        var items = new[] { new TipItem(BrushTip.Round, "Round", TipPreview(BrushTip.Round, light)) }
            .Concat(_tips.All.Select(t => new TipItem(t.Id, t.Name, TipPreview(t.Id, light)))).ToList();
        var combo = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = Math.Max(0, items.FindIndex(i => i.Id == _options.BrushTip)),
            MinWidth = 126,
            MaxWidth = 170,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            ItemTemplate = new FuncDataTemplate<TipItem>((item, _) => item is null ? null : new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Children =
                {
                    new Image { Source = item.Preview, Width = 18, Height = 18 },
                    new TextBlock { Text = item.Name, VerticalAlignment = VerticalAlignment.Center },
                },
            }),
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not TipItem item || item.Id == _options.BrushTip) return;
            _options.BrushTip = item.Id;
            // Hardness makes way for angle and spacing. Not from within the list's own event, as this replaces the list.
            Dispatcher.UIThread.Post(BuildOptionsBar);
        };
        combo.DropDownClosed += (_, _) => Canvas.Focus();
        ToolTip.SetTip(combo, "Shape of the brush");

        var fromImage = new MenuItem { Header = "Add Tip from Image File..." };
        fromImage.Click += async (_, _) => await AddTipFromFileAsync();
        var fromSelection = new MenuItem { Header = "Add Tip from Selection" };
        fromSelection.Click += (_, _) => AddTipFromSelection();
        var delete = new MenuItem { Header = "Delete This Tip", IsEnabled = BrushTipStore.IsOwn(_options.BrushTip) };
        delete.Click += (_, _) =>
        {
            _tips.Delete(_options.BrushTip);
            _tipPreviews.Clear();
            _options.BrushTip = BrushTip.Round;
            BuildOptionsBar();
        };
        var more = new Button
        {
            Classes = { "icon-btn" },
            Content = "⋯",
            Width = 24,
            Height = 22,
            Padding = new Avalonia.Thickness(0),
            FontSize = 12,
            Flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Items = { fromImage, fromSelection, new Separator(), delete } },
        };
        ToolTip.SetTip(more, "Add or delete brush tips");
        Avalonia.Automation.AutomationProperties.SetName(more, "Brush tips");
        OptionsBar.Children.Add(OptionGroup(LabelText("Tip"), combo, more));
    }

    private void AddTip(string name, Surface picture)
    {
        try
        {
            if (_tips.Add(name, picture) is not { } tip)
            {
                StatusMessage.Text = "There is nothing in the picture that could paint: it is empty or white.";
                return;
            }
            _options.BrushTip = tip.Id;
            BuildOptionsBar();
            StatusMessage.Text = $"Brush tip \"{tip.Name}\" added.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowMessage("Brush Tip", $"The brush tip could not be stored:\n{e.Message}");
        }
    }

    private void AddTipFromSelection()
    {
        FinalizePendingTool();
        if (_active is null || ExtractSelection(_active, merged: false) is not { } picture) return;
        using (picture) AddTip(_active.Document.ActiveLayer.Name, picture);
    }

    private async Task AddTipFromFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Brush Tip from Image", AllowMultiple = false, FileTypeFilter = PickerTypes() });
        if (files.Count == 0) return;
        string path = files[0].Path.LocalPath;
        try
        {
            using var picture = await Task.Run(() => ImageIO.LoadPicture(path));
            AddTip(Path.GetFileNameWithoutExtension(path), picture);
        }
        catch (Exception e)
        {
            ShowMessage("Brush Tip", $"Could not open the image:\n{e.Message}");
        }
    }

    private void AddSymmetryOption()
    {
        AddComboOption("Symmetry", new[] { "Off", "Left and right", "Top and bottom", "Four quarters", "Around the center" }, (int)_options.Symmetry, i =>
        {
            _options.Symmetry = (SymmetryMode)i;
            Canvas.InvalidateVisual();
            Dispatcher.UIThread.Post(BuildOptionsBar);
        });
        if (_options.Symmetry == SymmetryMode.Radial)
            AddNumberOption("Parts", _options.SymmetrySegments, 2, 32, v => { _options.SymmetrySegments = (int)Math.Round(v); Canvas.InvalidateVisual(); });
    }
}
