using BitBrush.Imaging;
using BitBrush.IO;
using BitBrush.Plugins;

namespace BitBrush.App.Services;

/// <summary>A loaded plugin with what it offers.</summary>
public sealed class PluginEntry
{
    public required IBitBrushPlugin Plugin { get; init; }
    public required string Path { get; init; }

    /// <summary>Shipped with the app, so it cannot be removed, only switched off.</summary>
    public required bool IsBundled { get; init; }

    public required IReadOnlyList<IEffect> Effects { get; init; }
    public required IReadOnlyList<IFileType> FileTypes { get; init; }
    public bool IsEnabled { get; internal set; } = true;
}

/// <summary>
/// Loads the bundled and the user's own plugins, and offers their effects and file types to the rest of the app
/// through the registries. Switching one off takes effect at once and is remembered.
/// </summary>
public sealed class PluginManager
{
    private readonly PluginLoader _loader;
    private readonly SettingsService _paths;
    private readonly AppSettings _settings;
    private readonly string _bundledDirectory;
    private readonly List<PluginEntry> _entries = new();
    private readonly List<PluginLoadError> _errors = new();

    public PluginManager(PluginLoader loader, SettingsService paths, AppSettings settings, string? bundledDirectory = null)
    {
        _loader = loader;
        _paths = paths;
        _settings = settings;
        _bundledDirectory = bundledDirectory ?? AppContext.BaseDirectory;
    }

    public IReadOnlyList<PluginEntry> Entries => _entries;
    public IReadOnlyList<PluginLoadError> Errors => _errors;

    /// <summary>The registered effects changed, so menus must be rebuilt.</summary>
    public event Action? Changed;

    public void Load()
    {
        _entries.Clear();
        _errors.Clear();
        Include(_loader.LoadFromDirectories(new[]
        {
            Path.Combine(_bundledDirectory, "Effects"),
            Path.Combine(_bundledDirectory, "FileTypes"),
            _paths.PluginEffectDirectory,
            _paths.PluginFileTypeDirectory,
        }));
        Register();
    }

    public void SetEnabled(PluginEntry entry, bool enabled)
    {
        if (entry.IsEnabled == enabled) return;
        entry.IsEnabled = enabled;
        _settings.DisabledPlugins.RemoveAll(id => SameId(id, entry.Plugin.Id));
        if (!enabled) _settings.DisabledPlugins.Add(entry.Plugin.Id);
        _paths.Save(_settings);
        Register();
    }

    /// <summary>
    /// Copy a plugin file into the user's plugin folder and load it. Returns what to tell the user; the plugin is
    /// null when the file was not one, and then nothing is left behind.
    /// </summary>
    public (PluginEntry? Added, string Message) Add(string file)
    {
        string name = Path.GetFileName(file), target = Path.Combine(_paths.PluginEffectDirectory, name);
        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(target), StringComparison.Ordinal))
            return (null, $"{name} is already in the plugin folder.");
        // Look at the original first: a file that is no plugin, or one the app already has, is not copied at all.
        var probe = _loader.LoadFile(file);
        if (probe.Errors.Count > 0) return (null, $"{name} could not be added.\n{probe.Errors[0].Message}");
        if (probe.Plugins.FirstOrDefault(p => _entries.Any(e => e.IsBundled && SameId(e.Plugin.Id, p.Id))) is { } bundled)
            return (null, $"{bundled.Name} is already included with BitBrushLX.");

        bool replaces = File.Exists(target) || probe.Plugins.Any(p => _entries.Any(e => SameId(e.Plugin.Id, p.Id)));
        Directory.CreateDirectory(_paths.PluginEffectDirectory);
        // Through a temporary file and a rename: the old version may be in use, and writing into it would crash the app.
        string temporary = target + ".new";
        File.Copy(file, temporary, overwrite: true);
        File.Move(temporary, target, overwrite: true);
        if (replaces)
        {
            foreach (var old in _entries.Where(e => !e.IsBundled && !SamePath(e.Path, target) && probe.Plugins.Any(p => SameId(p.Id, e.Plugin.Id))))
                File.Delete(old.Path); // the same plugin under another file name would win over the new one
            return (null, $"{name} was updated. The new version is used after a restart.");
        }

        int known = _entries.Count;
        Include(_loader.LoadFile(target));
        Register();
        var added = _entries.Skip(known).FirstOrDefault();
        return (added, added is null ? $"{name} was copied, but could not be loaded." : $"{added.Plugin.Name} was added.");
    }

    /// <summary>Delete one of the user's own plugins from the plugin folder and stop offering what it brought.</summary>
    public void Remove(PluginEntry entry)
    {
        if (entry.IsBundled) throw new InvalidOperationException("A bundled plugin cannot be removed.");
        File.Delete(entry.Path);
        // One file can hold several plugins.
        foreach (var gone in _entries.Where(e => SamePath(e.Path, entry.Path)).ToList())
        {
            Unregister(gone);
            _entries.Remove(gone);
            _settings.DisabledPlugins.RemoveAll(id => SameId(id, gone.Plugin.Id));
        }
        _paths.Save(_settings);
        Register();
    }

    private void Include(PluginLoadResult loaded)
    {
        _errors.AddRange(loaded.Errors);
        foreach (var plugin in loaded.Plugins)
        {
            string path = plugin.GetType().Assembly.Location;
            try
            {
                _entries.Add(new PluginEntry
                {
                    Plugin = plugin,
                    Path = path,
                    IsBundled = path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_bundledDirectory)) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        && !path.StartsWith(Path.GetFullPath(_paths.PluginEffectDirectory), StringComparison.Ordinal)
                        && !path.StartsWith(Path.GetFullPath(_paths.PluginFileTypeDirectory), StringComparison.Ordinal),
                    Effects = (plugin as IEffectPlugin)?.CreateEffects().ToList() ?? new List<IEffect>(),
                    FileTypes = (plugin as IFileTypePlugin)?.CreateFileTypes().ToList() ?? new List<IFileType>(),
                    IsEnabled = !_settings.DisabledPlugins.Any(id => SameId(id, plugin.Id)),
                });
            }
            catch (Exception ex)
            {
                // One plugin that fails to set itself up must not take the others, or the app, with it.
                _errors.Add(new PluginLoadError { Path = path, Message = ex.Message });
            }
        }
    }

    /// <summary>Bring the registries in line with the enabled plugins.</summary>
    private void Register()
    {
        foreach (var entry in _entries) Unregister(entry);
        // Bundled plugins come before the user's. An older build of the same plugin left in the user's folder can carry
        // different ids; an effect whose name and kind a plugin already offers is skipped, so menus do not list it twice.
        var names = new HashSet<(string Name, bool IsAdjustment)>();
        foreach (var entry in _entries.Where(e => e.IsEnabled))
        {
            foreach (var effect in entry.Effects)
                if (names.Add((effect.Name.ToLowerInvariant(), effect.IsAdjustment)) && EffectRegistry.Find(effect.Id) is null) EffectRegistry.Register(effect);
            foreach (var type in entry.FileTypes) FileTypeRegistry.Register(type);
        }
        Changed?.Invoke();
    }

    private static void Unregister(PluginEntry entry)
    {
        foreach (var effect in entry.Effects) EffectRegistry.Unregister(effect.Id);
        foreach (var type in entry.FileTypes) FileTypeRegistry.Unregister(type);
    }

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.Ordinal);
}
