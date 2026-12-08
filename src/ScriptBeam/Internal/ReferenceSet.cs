using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.CodeAnalysis;

namespace ScriptBeam.Internal;

/// <summary>
/// The metadata references of a compilation: the shared .NET framework, the configured assemblies, and the assemblies
/// of the context and result types and of their generic arguments.
/// </summary>
internal sealed class ReferenceSet
{
    // One reference per file for the whole process: the memory is bounded by the number of distinct assemblies.
    // The Lazy makes sure each file is read once, even when several compilations ask for it at the same time.
    private static readonly ConcurrentDictionary<string, Lazy<MetadataReference>> ByPath = new(StringComparer.OrdinalIgnoreCase);

    // PublicationOnly does not keep a failure, so every later call reports it again with its own message.
    private static readonly Lazy<string[]> FrameworkPaths = new(FindFrameworkPaths, LazyThreadSafetyMode.PublicationOnly);

    private readonly string[] basePaths;

    public ReferenceSet(IEnumerable<Assembly> references)
    {
        var configured = references.Select(PathOf).ToArray();
        basePaths = FrameworkPaths.Value.Concat(configured).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public IReadOnlyList<MetadataReference> For(Type contextType, Type resultType)
    {
        var typePaths = new List<string>();
        AddAssembliesOf(contextType, typePaths);
        AddAssembliesOf(resultType, typePaths);

        return basePaths
            .Concat(typePaths)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Get)
            .ToArray();
    }

    private static MetadataReference Get(string path)
    {
        var reference = ByPath.GetOrAdd(path, static p => new Lazy<MetadataReference>(() => MetadataReference.CreateFromFile(p)));
        try
        {
            return reference.Value;
        }
        catch
        {
            // A file that could not be read is tried again by the next compilation that needs it.
            ByPath.TryRemove(new KeyValuePair<string, Lazy<MetadataReference>>(path, reference));
            throw;
        }
    }

    private static void AddAssembliesOf(Type type, List<string> paths)
    {
        if (type.HasElementType)
        {
            AddAssembliesOf(type.GetElementType()!, paths);
            return;
        }

        paths.Add(PathOf(type.Assembly));
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                AddAssembliesOf(argument, paths);
            }
        }
    }

    private static string PathOf(Assembly assembly)
    {
        var location = assembly.IsDynamic ? "" : assembly.Location;
        if (string.IsNullOrEmpty(location))
        {
            throw new NotSupportedException(
                $"The assembly '{assembly.FullName}' has no file on disk. Scripts can only reference assemblies loaded from a file.");
        }

        return location;
    }

    private static string[] FindFrameworkPaths()
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (string.IsNullOrEmpty(folder) || AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string trusted)
        {
            throw new NotSupportedException(
                $"The assembly '{typeof(object).Assembly.GetName().Name}' has no file on disk, or the list of trusted platform assemblies is missing. " +
                "ScriptBeam needs the assemblies of the .NET framework as files on disk, which a single-file publish does not provide.");
        }

        return trusted
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
