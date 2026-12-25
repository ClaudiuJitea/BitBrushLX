using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;

namespace BitBrush.App;

/// <summary>The swatches in the Colors panel: the built-in palette, or the user's own.</summary>
public partial class MainWindow
{
    private List<ColorBgra> _palette = new();

    private static List<ColorBgra> DefaultPalette()
    {
        var colors = new List<ColorBgra>();
        for (int step = 0; step < 12; step++)
        {
            byte v = (byte)Math.Round(step * 255.0 / 11.0);
            colors.Add(new ColorBgra(v, v, v, 255));
        }
        foreach (double l in new[] { 0.22, 0.36, 0.50, 0.66, 0.82 })
            for (int hue = 0; hue < 12; hue++)
                colors.Add(EffectMath.FromHsl(new BitBrush.Imaging.HslColor(hue / 12.0, 0.78, l)));
        return colors;
    }

    private void RefreshPalette()
    {
        // The settings hold a palette only when it is the user's own.
        _palette = new List<ColorBgra>();
        foreach (var hex in App.Settings.Palette.Take(PaletteFile.MaxColors))
        {
            try { _palette.Add(ColorBgra.FromHex(hex)); }
            catch (FormatException) { }
        }
        if (_palette.Count == 0) _palette = DefaultPalette();
        PalettePanel.Children.Clear();
        for (int i = 0; i < _palette.Count; i++) PalettePanel.Children.Add(MakeSwatch(_palette[i], 14, i));
    }

    private void SetPalette(IEnumerable<ColorBgra> colors)
    {
        App.Settings.Palette = colors.Select(c => c.ToHex()).ToList();
        App.SettingsService.Save(App.Settings);
        RefreshPalette();
    }

    /// <summary>A colour to click; <paramref name="index"/> is its place in the palette, for the commands that change it.</summary>
    private Button MakeSwatch(ColorBgra color, double height, int? index = null)
    {
        var button = new Button
        {
            Classes = { "swatch-btn" },
            Height = height,
            Margin = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
        };
        AutomationProperties.SetName(button, $"#{color.ToHex()}");
        ToolTip.SetTip(button, $"#{color.ToHex()} (right-click for more)");
        button.Click += (_, _) => SetPrimary(color);

        MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            return item;
        }
        var menu = new ContextMenu();
        menu.Items.Add(Item("Use as Primary Color", () => SetPrimary(color)));
        menu.Items.Add(Item("Use as Secondary Color", () => SetSecondary(color)));
        menu.Items.Add(new Separator());
        if (index is { } i)
        {
            menu.Items.Add(Item("Replace With Primary Color", () => SetPalette(_palette.Select((c, n) => n == i ? _primary : c).ToList())));
            // The last one stays: an empty palette in the settings means the built-in one.
            if (_palette.Count > 1) menu.Items.Add(Item("Remove From Swatches", () => SetPalette(_palette.Where((_, n) => n != i).ToList())));
        }
        else menu.Items.Add(Item("Add to Swatches", () => AddToPalette(color)));
        button.ContextMenu = menu;
        return button;
    }

    private void AddToPalette(ColorBgra color)
    {
        if (_palette.Contains(color)) StatusMessage.Text = $"#{color.ToHex()} is already in the swatches.";
        else if (_palette.Count >= PaletteFile.MaxColors) StatusMessage.Text = $"The palette is full ({PaletteFile.MaxColors} colors).";
        else SetPalette(_palette.Append(color).ToList());
    }

    private void PaletteAdd_Click(object? sender, RoutedEventArgs e) => AddToPalette(_primary);

    private void PaletteReset_Click(object? sender, RoutedEventArgs e) => SetPalette(Array.Empty<ColorBgra>());

    private async void PaletteOpen_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Palette",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Palettes") { Patterns = new[] { "*.gpl", "*.txt", "*.hex" } }, FilePickerFileTypes.All },
        });
        if (files.Count > 0) OpenPalette(files[0].Path.LocalPath);
    }

    private void OpenPalette(string path)
    {
        try
        {
            SetPalette(PaletteFile.Load(path));
            StatusMessage.Text = $"Loaded {_palette.Count} colors from {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            ShowMessage("Open Palette", $"{Path.GetFileName(path)} could not be opened.\n\n{ex.Message}");
        }
    }

    private async void PaletteSave_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Palette As",
            SuggestedFileName = "palette.gpl",
            DefaultExtension = "gpl",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("GIMP palette") { Patterns = new[] { "*.gpl" } },
                new FilePickerFileType("Paint.NET palette") { Patterns = new[] { "*.txt" } },
                new FilePickerFileType("List of hex colors") { Patterns = new[] { "*.hex" } },
            },
        });
        if (file is null) return;
        string path = file.Path.LocalPath;
        try
        {
            PaletteFile.Save(path, _palette);
            StatusMessage.Text = $"Saved {_palette.Count} colors to {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowMessage("Save Palette", $"The palette could not be saved.\n\n{ex.Message}"); }
    }
}
