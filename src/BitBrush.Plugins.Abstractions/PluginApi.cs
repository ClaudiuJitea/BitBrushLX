using System.Reflection;
using System.Runtime.Loader;
using BitBrush.Imaging;
using BitBrush.IO;

namespace BitBrush.Plugins;

/// <summary>
/// Public BitBrushLX plugin API for effect and file-type plugins.
/// </summary>
public interface IBitBrushPlugin
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Author { get; }
}

public interface IEffectPlugin : IBitBrushPlugin
{
    IEnumerable<IEffect> CreateEffects();
}

public interface IFileTypePlugin : IBitBrushPlugin
{
    IEnumerable<IFileType> CreateFileTypes();
}

public sealed class PluginLoadError
{
    public required string Path { get; init; }
    public required string Message { get; init; }
}

public sealed class PluginLoadResult
{
    public List<IBitBrushPlugin> Plugins { get; } = new();
    public List<PluginLoadError> Errors { get; } = new();
}

/// <summary>
/// Discovers and loads plugins from per-user directories using a collectible AssemblyLoadContext.
/// Dependencies beside the plugin resolve through the context; framework assemblies are shared.
/// </summary>
public sealed class PluginLoader
{
    private readonly List<AssemblyLoadContext> _contexts = new();

    public PluginLoadResult LoadFromDirectories(IEnumerable<string> directories)
    {
        var result = new PluginLoadResult();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                LoadAssembly(file, result, seen);
            }
        }
        return result;
    }

    public PluginLoadResult LoadFile(string path)
    {
        var result = new PluginLoadResult();
        LoadAssembly(path, result, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return result;
    }

    private void LoadAssembly(string path, PluginLoadResult result, HashSet<string> seen)
    {
        try
        {
            var context = new PluginLoadContext(path);
            _contexts.Add(context);
            var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(path));
            bool found = false;
            foreach (var type in assembly.GetTypes())
            {
                if (type.IsAbstract || !typeof(IBitBrushPlugin).IsAssignableFrom(type)) continue;
                if (Activator.CreateInstance(type) is IBitBrushPlugin plugin)
                {
                    // The same plugin can be present in both the bundled and the per-user folder.
                    // The first copy wins, so Help > Plugins does not list it twice.
                    if (seen.Add(plugin.Id)) result.Plugins.Add(plugin);
                    found = true;
                }
            }
            if (!found) result.Errors.Add(new PluginLoadError { Path = path, Message = "This is not a BitBrushLX plugin." });
        }
        catch (Exception ex)
        {
            result.Errors.Add(new PluginLoadError { Path = path, Message = ex.Message });
        }
    }

    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;

        public PluginLoadContext(string pluginPath) : base(isCollectible: true)
        {
            _resolver = new AssemblyDependencyResolver(pluginPath);
        }

        // Always the app's own copies: a plugin's build folder often holds copies of them too, and with those its types
        // would not be the ones the app knows.
        private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
        {
            "BitBrush.Core", "BitBrush.Imaging", "BitBrush.IO", "BitBrush.Plugins.Abstractions", "SkiaSharp",
        };

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is { } name && Shared.Contains(name)) return null;
            string? path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}
