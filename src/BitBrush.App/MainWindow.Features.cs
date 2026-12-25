using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Imaging;

namespace BitBrush.App;

/// <summary>Effect menus, command search, shortcut list and selection refinement.</summary>
public sealed partial class MainWindow
{
    /// <summary>The blank image created at startup.</summary>
    private DocumentVm? _startImage;

    // ---- Adjustments and Effects menus ----

    private void BuildEffectMenus()
    {
        AdjustmentsMenu.Items.Clear();
        FillEffectMenu(AdjustmentsMenu, EffectMenuLayout.Adjustments, EffectRegistry.Adjustments, thirdPartySubmenus: false);

        EffectsMenu.Items.Clear();
        if (_lastEffect is not null && _lastConfig is not null)
        {
            var repeat = new MenuItem { Header = $"_Repeat {_lastEffect.Name}", InputGesture = new KeyGesture(Key.F, KeyModifiers.Control) };
            repeat.Click += async (_, _) => await RepeatLastEffectAsync();
            EffectsMenu.Items.Add(repeat);
        }
        var find = new MenuItem { Header = "_Find Effect...", InputGesture = new KeyGesture(Key.E, KeyModifiers.Control) };
        find.Click += FindCommand_Click;
        EffectsMenu.Items.Add(find);
        FillEffectMenu(EffectsMenu, EffectMenuLayout.Effects, EffectRegistry.Effects, thirdPartySubmenus: true);
    }

    private void FillEffectMenu(MenuItem menu, EffectMenuLayout.Group[][] layout, IEnumerable<IEffect> effects, bool thirdPartySubmenus)
    {
        var available = effects.ToList();
        var byId = available.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
        var placed = new HashSet<IEffect>();

        void AddSection(List<Control> items)
        {
            if (items.Count == 0) return;
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var item in items) menu.Items.Add(item);
        }

        foreach (var section in layout)
        {
            var items = new List<Control>();
            foreach (var group in section)
            {
                // Without the plugin pack most of a group can be missing: separators only go between entries that exist.
                var entries = new List<Control>();
                bool separate = false;
                foreach (var id in group.Ids)
                {
                    if (id == "-") { separate = entries.Count > 0; continue; }
                    if (!byId.TryGetValue(id, out var effect)) continue;
                    if (separate) entries.Add(new Separator());
                    separate = false;
                    entries.Add(EffectMenuItem(effect));
                    placed.Add(effect);
                }
                if (entries.Count == 0) continue;
                if (group.Title is null) items.AddRange(entries);
                else items.Add(Submenu(group.Title, entries));
            }
            AddSection(items);
        }

        var others = available.Where(e => !placed.Contains(e)).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!thirdPartySubmenus)
        {
            AddSection(others.Select(e => (Control)EffectMenuItem(e)).ToList());
            return;
        }
        // Other plugins: into the group of the same name if there is one, else a submenu of their own.
        var own = new List<Control>();
        foreach (var category in others.GroupBy(e => e.Category, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key))
        {
            string title = category.Key.Equals("Blurs", StringComparison.OrdinalIgnoreCase) ? "Blur" : category.Key;
            var existing = menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Items.Count > 0 && string.Equals(m.Header as string, title, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                own.Add(Submenu(title, category.Select(e => (Control)EffectMenuItem(e))));
                continue;
            }
            existing.Items.Add(new Separator());
            foreach (var effect in category) existing.Items.Add(EffectMenuItem(effect));
        }
        AddSection(own);
    }

    private static MenuItem Submenu(string title, IEnumerable<Control> entries)
    {
        var submenu = new MenuItem { Header = title };
        foreach (var entry in entries) submenu.Items.Add(entry);
        return submenu;
    }

    private MenuItem EffectMenuItem(IEffect effect)
    {
        var item = new MenuItem { Header = EffectMenuLayout.Label(effect) };
        if (!string.IsNullOrWhiteSpace(effect.Description)) ToolTip.SetTip(item, effect.Description);
        item.Click += async (_, _) => await ShowEffectAsync(effect);
        return item;
    }

    // ---- Find Command ----

    private async void FindCommand_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new FindCommandDialog(CollectCommands());
        if (await dialog.ShowDialog<bool>(this)) dialog.Selected?.Run();
    }

    /// <summary>Every menu command that can be used now, plus the tools.</summary>
    private List<CommandEntry> CollectCommands()
    {
        var entries = new List<CommandEntry>();
        foreach (var (id, button) in _toolButtons)
        {
            var (name, key) = SplitTip(AutomationProperties.GetName(button) ?? id);
            entries.Add(new CommandEntry(name, "Tool", key, "", () => ActivateTool(id)));
        }
        foreach (var menu in MainMenu.Items.OfType<MenuItem>()) Collect(menu, Plain(menu.Header));
        return entries;

        void Collect(MenuItem parent, string place)
        {
            foreach (var item in parent.Items.OfType<MenuItem>())
            {
                string name = Plain(item.Header);
                if (item.Items.Count > 0) { Collect(item, $"{place} › {name}"); continue; }
                if (!item.IsEnabled || name.StartsWith("Find ", StringComparison.Ordinal)) continue;
                entries.Add(new CommandEntry(name, place, GestureText(item.InputGesture), ToolTip.GetTip(item) as string ?? "",
                    () => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent))));
            }
        }
    }

    private static string Plain(object? header) => (header as string ?? "").Replace("_", "", StringComparison.Ordinal);

    /// <summary>"Pencil (P)" → "Pencil", "P".</summary>
    private static (string Name, string Key) SplitTip(string tip)
    {
        int open = tip.LastIndexOf(" (", StringComparison.Ordinal);
        return open > 0 && tip.EndsWith(')') ? (tip[..open], tip[(open + 2)..^1]) : (tip, "");
    }

    private static string GestureText(KeyGesture? gesture)
    {
        if (gesture is null) return "";
        string key = gesture.Key switch
        {
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.D0 => "0",
            Key.Back => "Backspace",
            Key.PageUp => "Page Up",
            Key.PageDown => "Page Down",
            _ => gesture.Key.ToString(),
        };
        string text = "";
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control)) text += "Ctrl+";
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt)) text += "Alt+";
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift)) text += "Shift+";
        return text + key;
    }

    // ---- Keyboard shortcuts ----

    private async void Shortcuts_Click(object? sender, RoutedEventArgs e) => await new ShortcutsDialog(ShortcutSections()).ShowDialog(this);

    private List<(string, IReadOnlyList<(string, string)>)> ShortcutSections()
    {
        var sections = new List<(string, IReadOnlyList<(string, string)>)>
        {
            ("Tools", _toolButtons.Values.Select(b => SplitTip(AutomationProperties.GetName(b) ?? "")).Where(t => t.Key.Length > 0).Select(t => (t.Key, t.Name)).ToList()),
            ("While drawing", new[]
            {
                ("[  and  ]", "Smaller or larger brush"),
                ("X", "Swap primary and secondary color"),
                ("D", "Reset colors to black and white"),
                ("Right button", "Draw with the secondary color"),
                ("Alt+click", "Pick a color with a paint tool"),
                ("Shift", "Straight lines, equal sides, 15° angles"),
                ("Ctrl+click", "Set the source of the Clone Stamp"),
                ("Enter", "Finish a shape, line, gradient or move"),
                ("Ctrl+Enter", "Finish text"),
                ("Esc", "Cancel it"),
                ("Arrow keys", "Move pixels or selection by 1 px (Shift: 10 px)"),
                ("Ctrl+drag a corner", "Distort moved pixels (with Shift: perspective)"),
                ("Ctrl+drag an edge", "Skew moved pixels"),
                ("Click a text", "Edit it again with the Text tool"),
            }),
            ("Moving around", new[]
            {
                ("Ctrl+wheel", "Zoom at the pointer"),
                ("Space+drag", "Pan with any tool"),
                ("Middle button", "Pan"),
                ("Drag from a ruler", "Add a guide; drag its mark on the ruler to move it"),
            }),
            ("Layers panel", new[]
            {
                ("Ctrl+click, Shift+click", "Select several layers, to put them in a folder, merge, delete or drag them"),
                ("Drag", "Change the order, or drop on a folder to put layers in it"),
                ("Double-click", "Name, opacity and other properties"),
            }),
        };
        foreach (var menu in MainMenu.Items.OfType<MenuItem>())
        {
            var rows = new List<(string, string)>();
            Collect(menu, rows);
            if (rows.Count > 0) sections.Add((Plain(menu.Header), rows));
        }
        return sections;

        static void Collect(MenuItem parent, List<(string, string)> rows)
        {
            foreach (var item in parent.Items.OfType<MenuItem>())
            {
                if (item.InputGesture is { } gesture) rows.Add((GestureText(gesture), Plain(item.Header).TrimEnd('.')));
                Collect(item, rows);
            }
        }
    }

    private void WindowMenu_Opened(object? sender, RoutedEventArgs e)
    {
        ToolsPanelMenu.IsChecked = ToolsPanel.IsVisible;
        HistoryPanelMenu.IsChecked = HistoryPanel.IsVisible;
        LayersPanelMenu.IsChecked = LayersPanel.IsVisible;
        ColorsPanelMenu.IsChecked = ColorsPanel.IsVisible;
    }

    // ---- Refining the selection ----

    private async void GrowSelection_Click(object? sender, RoutedEventArgs e)
        => await RefineSelectionAsync("Expand Selection", "Expand by (px)", 5, "Moves the edge outwards.", (mask, v) => mask.Grow(v));

    private async void ShrinkSelection_Click(object? sender, RoutedEventArgs e)
        => await RefineSelectionAsync("Contract Selection", "Contract by (px)", 5, "Moves the edge inwards. The border of the image is not an edge.", (mask, v) => mask.Shrink(v));

    private async void BorderSelection_Click(object? sender, RoutedEventArgs e)
        => await RefineSelectionAsync("Border Selection", "Width (px)", 5, "Selects a band along the edge, for example to fill it as a frame.", (mask, v) => mask.Border(v));

    private async void FeatherSelection_Click(object? sender, RoutedEventArgs e)
        => await RefineSelectionAsync("Feather Selection", "Radius (px)", 10, "Softens the edge, so that fills, effects and copies fade out. The outline is drawn where the selection is half as strong.", (mask, v) => mask.Feather(v));

    private async Task RefineSelectionAsync(string title, string label, double amount, string hint, Func<SelectionMask, double, SelectionMask> refine)
    {
        FinalizePendingTool();
        if (_active is not { } vm) return;
        var original = vm.Document.Selection;
        if (original.IsEmpty) { StatusMessage.Text = "Select something first."; return; }
        void Preview(double value)
        {
            vm.Document.SetSelection(refine(original, value));
            Canvas.InvalidateVisual();
            UpdateStatus();
        }
        var dialog = new AmountDialog(title, label, amount, 500, hint);
        dialog.AmountChanged += Preview;
        Preview(amount);
        bool ok = await dialog.ShowDialog<bool>(this);
        vm.Document.SetSelection(original);
        Canvas.InvalidateVisual();
        UpdateStatus();
        if (ok && _active == vm) ApplySelection(refine(original, dialog.Amount), title);
    }

    private void SelectLayerPixels_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        using var shown = doc.ActiveFolder is { } folder ? doc.RenderFolder(folder) : doc.ActiveLayer.Bake(withOpacity: false);
        var mask = SelectionMask.FromAlpha(shown);
        if (mask.IsEmpty) { StatusMessage.Text = "The layer is empty."; return; }
        ApplySelection(mask, "Select Layer Pixels");
    }

    /// <summary>Copy the selected pixels to a new layer in the same place, without using the clipboard.</summary>
    private void LayerViaCopy_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        if (doc.Selection.IsEmpty) { DuplicateLayer_Click(sender, e); return; }
        // What a selected folder shows, or the layer with its mask worked in.
        var item = doc.ActiveItem;
        using var source = doc.ActiveFolder is { } folder ? doc.RenderFolder(folder) : doc.ActiveLayer.Bake(withOpacity: false);
        var layer = new Layer(doc.Width, doc.Height, $"{item.Name} copy")
        {
            BlendMode = doc.ActiveFolder is null ? doc.ActiveLayer.BlendMode : doc.ActiveFolder.BlendMode ?? LayerBlendMode.Normal,
            Opacity = item.Opacity,
        };
        var bounds = doc.Selection.GetBounds();
        for (int y = bounds.Y; y < bounds.Bottom; y++)
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cover = doc.Selection[x, y];
                if (cover != 0) layer.Surface[x, y] = source[x, y].ScaleAlpha(cover);
            }
        if (IsFullyTransparent(layer.Surface)) { layer.Dispose(); ReportNothingToCopy(); return; }
        var before = DocumentState.Capture(doc);
        doc.AddLayer(layer, doc.ActiveLayerIndex + 1);
        PushDocumentStateChange("Layer via Copy", before, _active);
    }
}
