using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BitBrush.App.Controls;
using BitBrush.Core;

namespace BitBrush.App.Dialogs;

/// <summary>Something the user can start by name: a menu command, an effect or a tool.</summary>
public sealed record CommandEntry(string Name, string Place, string Shortcut, string Description, Action Run);

/// <summary>Type a few letters of any command, effect or tool and press Enter to run it.</summary>
public sealed class FindCommandDialog : Window
{
    private readonly IReadOnlyList<CommandEntry> _entries;
    private readonly TextBox _query;
    private readonly ListBox _list;
    private readonly TextBlock _none;

    public FindCommandDialog(IReadOnlyList<CommandEntry> entries)
    {
        _entries = entries;
        Title = "Find Command or Effect";
        Dlg.InitModal(this, 520);
        _query = new TextBox { Watermark = "Type a name, for example blur, crop or layer", FontSize = 13 };
        _list = new ListBox
        {
            Height = 372,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<CommandEntry>((entry, _) => entry is null ? null : Row(entry)),
        };
        _none = new TextBlock
        {
            Text = "Nothing matches.",
            FontSize = 12,
            Opacity = 0.6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 24, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        _query.TextChanged += (_, _) => Refresh();
        _query.AddHandler(KeyDownEvent, OnQueryKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _list.Tapped += (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is CommandEntry) Accept();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close(false);
        };
        Content = new Border
        {
            Padding = new Thickness(14),
            Child = new StackPanel { Spacing = 10, Children = { _query, new Panel { Children = { _list, _none } } } },
        };
        Refresh();
    }

    public CommandEntry? Selected { get; private set; }

    public string Query { get => _query.Text ?? ""; set => _query.Text = value; }

    /// <summary>Entries containing every word typed; names that start with it come first, then words in the name, then the rest, each in menu order.</summary>
    public static IReadOnlyList<CommandEntry> Search(IReadOnlyList<CommandEntry> entries, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return entries;
        return entries
            .Select((entry, order) => (entry, order, score: words.Sum(w => Score(entry, w))))
            .Where(x => words.All(w => Score(x.entry, w) > 0))
            .OrderByDescending(x => x.score).ThenBy(x => x.order)
            .Select(x => x.entry).ToList();
    }

    private static int Score(CommandEntry entry, string word)
    {
        int at = entry.Name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (at == 0) return 100;
        if (at > 0) return char.IsLetterOrDigit(entry.Name[at - 1]) ? 40 : 70;
        if (entry.Place.Contains(word, StringComparison.OrdinalIgnoreCase)) return 20;
        return entry.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ? 5 : 0;
    }

    private void Refresh()
    {
        var found = Search(_entries, Query);
        _list.ItemsSource = found;
        _list.SelectedIndex = found.Count > 0 ? 0 : -1;
        if (found.Count > 0) _list.ScrollIntoView(0);
        _none.IsVisible = found.Count == 0;
    }

    private void OnQueryKey(object? sender, KeyEventArgs e)
    {
        int step = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, Key.PageUp => -10, _ => 0 };
        if (step != 0 && _list.ItemCount > 0)
        {
            _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + step, 0, _list.ItemCount - 1);
            _list.ScrollIntoView(_list.SelectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            Accept();
            e.Handled = true;
        }
    }

    private void Accept()
    {
        if (_list.SelectedItem is not CommandEntry entry) return;
        Selected = entry;
        Close(true);
    }

    private static Control Row(CommandEntry entry)
    {
        var name = new TextBlock { Text = entry.Name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var place = new TextBlock { Text = entry.Place, FontSize = 11, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var keys = new TextBlock { Text = entry.Shortcut, FontSize = 11, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, MinWidth = 88 };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Height = 28, Margin = new Thickness(8, 0), Background = Brushes.Transparent };
        Grid.SetColumn(place, 1);
        Grid.SetColumn(keys, 2);
        grid.Children.Add(name);
        grid.Children.Add(place);
        grid.Children.Add(keys);
        if (entry.Description.Length > 0) ToolTip.SetTip(grid, entry.Description);
        return grid;
    }
}

/// <summary>All keyboard shortcuts and mouse gestures on one page.</summary>
public sealed class ShortcutsDialog : Window
{
    public ShortcutsDialog(IReadOnlyList<(string Title, IReadOnlyList<(string Keys, string Action)> Rows)> sections)
    {
        Title = "Keyboard Shortcuts";
        Dlg.InitModal(this, 760);
        // Fill the two columns evenly, whatever the number of shortcuts per section.
        var columns = new[] { new StackPanel { Spacing = 14 }, new StackPanel { Spacing = 14 } };
        var heights = new int[2];
        foreach (var (title, rows) in sections)
        {
            int target = heights[0] <= heights[1] ? 0 : 1;
            heights[target] += rows.Count + 2;
            columns[target].Children.Add(Dlg.Section(title, rows.Select(Row).ToArray()));
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*"), Margin = new Thickness(0, 0, 12, 0) };
        Grid.SetColumn(columns[1], 2);
        grid.Children.Add(columns[0]);
        grid.Children.Add(columns[1]);
        var scroll = new ScrollViewer { MaxHeight = 540, Content = grid };
        Content = Dlg.Shell(scroll, Dlg.MakeButton("Close", () => Close(true), primary: true, isCancel: true));
    }

    private static Control Row((string Keys, string Action) row)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("132,*") };
        var keys = new TextBlock { Text = row.Keys, FontSize = 11.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var action = new TextBlock { Text = row.Action, FontSize = 12, Opacity = 0.85, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(action, 1);
        grid.Children.Add(keys);
        grid.Children.Add(action);
        return grid;
    }
}

/// <summary>Asks for one amount and reports it while it is being changed, for a live preview.</summary>
public sealed class AmountDialog : Window
{
    private readonly StudioNumberStepper _amount;

    public AmountDialog(string title, string label, double value, double max, string hint)
    {
        Title = title;
        Dlg.InitModal(this, 360);
        _amount = Dlg.Stepper(value, 1, max);
        _amount.ValueChanged += v => AmountChanged?.Invoke(v);
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Dlg.Card(Dlg.FormRow(label, _amount)),
                new TextBlock { Text = hint, FontSize = 11.5, Opacity = 0.65, TextWrapping = TextWrapping.Wrap },
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("OK", () => Close(true), primary: true));
    }

    public double Amount => _amount.Value;

    public event Action<double>? AmountChanged;
}

/// <summary>A guide at an exact place.</summary>
public sealed class GuideDialog : Window
{
    private readonly ComboBox _direction;
    private readonly StudioNumberStepper _position;

    public GuideDialog(int width, int height)
    {
        Title = "New Guide";
        Dlg.InitModal(this, 360);
        _direction = new ComboBox { ItemsSource = new[] { "Vertical", "Horizontal" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _position = Dlg.Stepper(Math.Round(width / 2.0), 0, Math.Max(width, height), 1);
        var unit = new ComboBox { ItemsSource = new[] { "Pixels", "Percent of the image" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        double Size() => _direction.SelectedIndex == 0 ? width : height;
        unit.SelectionChanged += (_, _) =>
        {
            _percent = unit.SelectedIndex == 1;
            _position.Value = Math.Round(_percent ? _position.Value / Size() * 100 : _position.Value * Size() / 100);
        };
        _guide = () =>
        {
            double at = _percent ? _position.Value * Size() / 100 : _position.Value;
            return new Guide(_direction.SelectedIndex == 0, Math.Clamp(at, 0, Size()));
        };
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Dlg.Card(Dlg.FormRow("Direction", _direction, 100), Dlg.FormRow("Position", _position, 100), Dlg.FormRow("Unit", unit, 100)),
                new TextBlock { Text = "Guides can also be dragged out of the rulers.", FontSize = 11.5, Opacity = 0.65, TextWrapping = TextWrapping.Wrap },
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Add", () => Close(true), primary: true));
    }

    private readonly Func<Guide> _guide;
    private bool _percent;

    public Guide Guide => _guide();
}
