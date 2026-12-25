using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BitBrush.App.Services;

namespace BitBrush.App.Dialogs;

/// <summary>Lists the plugins with what they add, and switches them on and off, adds and removes them.</summary>
public sealed class PluginsDialog : Window
{
    private readonly PluginManager _plugins;
    private readonly TextBox _search;
    private readonly StackPanel _rows;
    private readonly TextBlock _summary;
    private readonly TextBlock _status;
    private readonly HashSet<string> _open = new(StringComparer.OrdinalIgnoreCase);

    public PluginsDialog(PluginManager plugins, string folder, Action<string> openFolder)
    {
        _plugins = plugins;
        Title = "Plugins";
        Dlg.InitModal(this, 640);
        _search = new TextBox { Watermark = "Search plugins and effects", FontSize = 12.5, Width = 250 };
        _search.TextChanged += (_, _) => Refresh();
        _summary = new TextBlock { FontSize = 12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock { FontSize = 11.5, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        _rows = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 0) };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_search, 1);
        top.Children.Add(_summary);
        top.Children.Add(_search);
        var body = new StackPanel
        {
            Spacing = 12,
            Children = { top, new ScrollViewer { Height = 430, Content = _rows }, _status },
        };
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Dlg.MakeButton("Add Plugin...", async () => await AddAsync()),
                Dlg.MakeButton("Open Folder", () =>
                {
                    Directory.CreateDirectory(folder);
                    openFolder(folder);
                }),
            },
        };
        Content = Dlg.ShellWithLeftFooter(body, left, Dlg.MakeButton("Close", Close, primary: true, isCancel: true));
        Refresh();
    }

    public string Query { get => _search.Text ?? ""; set => _search.Text = value; }

    private void Refresh()
    {
        _rows.Children.Clear();
        int effects = _plugins.Entries.Where(e => e.IsEnabled).Sum(e => e.Effects.Count);
        int off = _plugins.Entries.Count(e => !e.IsEnabled);
        _summary.Text = $"{Count(_plugins.Entries.Count, "plugin")}, {Count(effects, "effect")}" + (off > 0 ? $", {off} switched off" : "");

        string query = Query.Trim();
        if (query.Length == 0)
            foreach (var error in _plugins.Errors) _rows.Children.Add(ErrorRow(Path.GetFileName(error.Path), error.Message));
        // The user's own first: those are the ones to manage.
        foreach (var entry in _plugins.Entries.Where(e => Matches(e, query)).OrderBy(e => e.IsBundled).ThenBy(e => e.Plugin.Name, StringComparer.OrdinalIgnoreCase))
            _rows.Children.Add(Row(entry, query));
        if (_rows.Children.Count == 0)
            _rows.Children.Add(new TextBlock { Text = query.Length == 0 ? "No plugins are installed." : "Nothing matches.", FontSize = 12, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24) });
    }

    private static bool Matches(PluginEntry entry, string query) => query.Length == 0
        || Contains(entry.Plugin.Name, query) || Contains(entry.Plugin.Author, query) || entry.Effects.Any(e => Contains(e.Name, query));

    private static bool Contains(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private Control Row(PluginEntry entry, string query)
    {
        var plugin = entry.Plugin;
        var enabled = new CheckBox { IsChecked = entry.IsEnabled, MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(enabled, $"Use {plugin.Name}");
        ToolTip.SetTip(enabled, "Use this plugin");
        enabled.IsCheckedChanged += (_, _) =>
        {
            _plugins.SetEnabled(entry, enabled.IsChecked == true);
            Refresh();
        };

        var name = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines!.Add(new Avalonia.Controls.Documents.Run(plugin.Name) { FontWeight = FontWeight.SemiBold });
        name.Inlines.Add(new Avalonia.Controls.Documents.Run($"  {plugin.Version}") { FontSize = 11 });
        var offers = new List<string>();
        if (entry.Effects.Count > 0) offers.Add(Count(entry.Effects.Count, "effect"));
        if (entry.FileTypes.Count > 0) offers.Add(Count(entry.FileTypes.Count, "file type"));
        offers.Add($"by {plugin.Author}");
        offers.Add(entry.IsBundled ? "included with BitBrushLX" : "added by you");
        var about = new TextBlock { Text = string.Join(" · ", offers), FontSize = 11.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis };

        // What it adds: shown on a click, or when a search found the plugin by one of its effects.
        var names = entry.Effects.Select(e => e.Name).Concat(entry.FileTypes.Select(t => t.Name)).ToList();
        var found = query.Length == 0 || Contains(plugin.Name, query) ? new List<string>() : names.Where(n => Contains(n, query)).ToList();
        var details = new TextBlock
        {
            Text = string.Join(", ", found.Count > 0 ? found : names),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            IsVisible = found.Count > 0 || _open.Contains(plugin.Id),
        };
        var texts = new StackPanel { Spacing = 2, Children = { name, about, details }, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(texts, "Click to show what it adds");
        texts.PointerPressed += (_, _) =>
        {
            details.IsVisible = !details.IsVisible;
            if (details.IsVisible) _open.Add(plugin.Id); else _open.Remove(plugin.Id);
        };
        texts.Opacity = entry.IsEnabled ? 1 : 0.55;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,12,*,Auto") };
        Grid.SetColumn(texts, 2);
        grid.Children.Add(enabled);
        grid.Children.Add(texts);
        if (!entry.IsBundled)
        {
            var remove = Dlg.MakeButton("Remove...", async () => await RemoveAsync(entry));
            remove.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(remove, 3);
            grid.Children.Add(remove);
        }
        return new Border { Classes = { "dialog-card" }, Padding = new Thickness(12, 9), Child = grid };
    }

    private static Control ErrorRow(string file, string message)
    {
        var card = new Border
        {
            Classes = { "dialog-card" },
            Padding = new Thickness(12, 9),
            BorderBrush = new SolidColorBrush(Color.Parse("#D97706")),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = $"{file} could not be loaded", FontSize = 13, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = message, FontSize = 11.5, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        return card;
    }

    private async Task AddAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add Plugin",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Plugins") { Patterns = new[] { "*.dll" } } },
        });
        if (files.Count == 0) return;
        string path = files[0].Path.LocalPath;
        var confirm = new ConfirmDialog("Add Plugin",
            $"Add {Path.GetFileName(path)}?\n\nA plugin is a program with the same access to your files as you. Only add it if you trust where it came from.", "Add", "Cancel");
        await confirm.ShowDialog(this);
        if (!confirm.Result) return;
        try { ShowStatus(_plugins.Add(path).Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowStatus($"The plugin could not be copied: {ex.Message}"); }
        Refresh();
    }

    private async Task RemoveAsync(PluginEntry entry)
    {
        var confirm = new ConfirmDialog("Remove Plugin", $"Remove {entry.Plugin.Name}?\n\nThis deletes the file\n{entry.Path}", "Remove", "Cancel");
        await confirm.ShowDialog(this);
        if (!confirm.Result) return;
        try
        {
            _plugins.Remove(entry);
            ShowStatus($"{entry.Plugin.Name} was removed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowStatus($"The plugin could not be removed: {ex.Message}"); }
        Refresh();
    }

    private void ShowStatus(string text)
    {
        _status.Text = text;
        _status.IsVisible = true;
    }
}
