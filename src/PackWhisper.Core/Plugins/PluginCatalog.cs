using System.Reflection;
using System.Runtime.Loader;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Plugins;

public enum PluginKind { Dissector, Analyzer, StreamAnalyzer }

/// <param name="Source">"builtin" or the DLL path.</param>
public sealed record PluginEntry(string Id, string Name, string Version, PluginKind Kind, string Source, bool Enabled);

/// <summary>
/// Discovers dissectors and analyzers (O1): the built-in assemblies plus every DLL in the
/// <c>plugins/</c> folder. A broken plugin never prevents the app from starting; the
/// error is reported through <c>onError</c> and the plugin is skipped.
/// </summary>
public sealed class PluginCatalog
{
    private readonly List<PluginEntry> _entries = new();
    private readonly List<IProtocolDissector> _dissectors = new();
    private readonly List<IStreamAnalyzer> _streamAnalyzers = new();
    private readonly List<IInsightAnalyzer> _analyzers = new();

    public IReadOnlyList<PluginEntry> Entries => _entries;
    public IReadOnlyList<IProtocolDissector> EnabledDissectors => _dissectors;
    /// <summary>TCP stream analyzers (TLS hellos, HTTP) used by connection tracking.</summary>
    public IReadOnlyList<IStreamAnalyzer> EnabledStreamAnalyzers => _streamAnalyzers;
    public IReadOnlyList<IInsightAnalyzer> EnabledAnalyzers => _analyzers;

    public static PluginCatalog Load(
        IEnumerable<Assembly> builtInAssemblies,
        string? pluginDirectory,
        ISet<string> disabledIds,
        Action<string, Exception>? onError = null)
    {
        var catalog = new PluginCatalog();
        foreach (var assembly in builtInAssemblies)
        {
            catalog.AddFrom(assembly, "builtin", disabledIds, onError);
        }

        if (pluginDirectory is not null && Directory.Exists(pluginDirectory))
        {
            foreach (var dll in Directory.EnumerateFiles(pluginDirectory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var context = new PluginLoadContext(dll);
                    var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(dll));
                    catalog.AddFrom(assembly, dll, disabledIds, onError);
                }
                catch (Exception ex)
                {
                    onError?.Invoke(dll, ex);
                }
            }
        }

        return catalog;
    }

    private void AddFrom(Assembly assembly, string source, ISet<string> disabledIds, Action<string, Exception>? onError)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).ToArray()!; }

        foreach (var type in types.Where(t => t is { IsClass: true, IsAbstract: false } && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            try
            {
                if (typeof(IProtocolDissector).IsAssignableFrom(type))
                {
                    var dissector = (IProtocolDissector)Activator.CreateInstance(type)!;
                    var d = dissector.Descriptor;
                    var enabled = !disabledIds.Contains(d.Id);
                    _entries.Add(new PluginEntry(d.Id, d.Name, d.Version, PluginKind.Dissector, source, enabled));
                    if (enabled) _dissectors.Add(dissector);
                }
                else if (typeof(IStreamAnalyzer).IsAssignableFrom(type))
                {
                    var analyzer = (IStreamAnalyzer)Activator.CreateInstance(type)!;
                    var d = analyzer.Descriptor;
                    var enabled = !disabledIds.Contains(d.Id);
                    _entries.Add(new PluginEntry(d.Id, d.Name, d.Version, PluginKind.StreamAnalyzer, source, enabled));
                    if (enabled) _streamAnalyzers.Add(analyzer);
                }
                else if (typeof(IInsightAnalyzer).IsAssignableFrom(type))
                {
                    var analyzer = (IInsightAnalyzer)Activator.CreateInstance(type)!;
                    var d = analyzer.Descriptor;
                    var enabled = !disabledIds.Contains(d.Id);
                    _entries.Add(new PluginEntry(d.Id, d.Name, d.Version, PluginKind.Analyzer, source, enabled));
                    if (enabled) _analyzers.Add(analyzer);
                }
            }
            catch (Exception ex)
            {
                onError?.Invoke($"{source}:{type.FullName}", ex);
            }
        }
    }

    /// <summary>
    /// Loads a plugin with its own dependencies but shares the abstractions assembly with
    /// the host, so <see cref="IProtocolDissector"/> is the same type on both sides.
    /// </summary>
    private sealed class PluginLoadContext(string pluginPath) : AssemblyLoadContext(isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == typeof(IProtocolDissector).Assembly.GetName().Name)
            {
                return null; // fall back to the host's copy
            }

            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}
