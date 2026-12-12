using System.Reflection;
using System.Runtime.Loader;
using ScriptBeam.Internal;

namespace ScriptBeam.Authoring.Tool;

/// <summary>
/// Compiles generated scripts with the engine's own compiler, against the context and result types read from the
/// compiled assembly of the scripts.
/// </summary>
/// <remarks>
/// The assembly of the scripts, what it depends on and the configured references are loaded into a private,
/// collectible load context, unloaded on dispose, so that the files are released when the run ends.
/// </remarks>
internal sealed class ScriptChecker : IDisposable
{
    private static readonly string[] BaseClasses = ["ScriptBeam.Authoring.Script`2", "ScriptBeam.Authoring.AsyncScript`2"];

    private readonly ScriptLoadContext context;
    private readonly Assembly scripts;
    private readonly IReadOnlyList<Assembly> references;
    private readonly ScriptCompiler compiler;

    private ScriptChecker(ScriptLoadContext context, Assembly scripts, IReadOnlyList<Assembly> references, IEnumerable<string> imports)
    {
        this.context = context;
        this.scripts = scripts;
        this.references = references;
        compiler = new ScriptCompiler(new ReferenceSet(references), imports, emitDebugInformation: false);
    }

    /// <summary>The file name of the assembly of the scripts.</summary>
    public string AssemblyFileName => Path.GetFileName(scripts.Location);

    /// <summary>
    /// Loads the assembly of the scripts and the references. Returns the checker, or the reason a file could not be
    /// loaded.
    /// </summary>
    /// <param name="assemblyPath">The full path of the compiled assembly that holds the script classes.</param>
    /// <param name="referencePaths">The full paths of the assemblies the engine references.</param>
    /// <param name="imports">Every namespace the engine imports, its defaults included when it uses them.</param>
    public static (ScriptChecker? Checker, string? Problem) Open(string assemblyPath, IEnumerable<string> referencePaths, IEnumerable<string> imports)
    {
        var context = new ScriptLoadContext(assemblyPath);
        var (kind, path) = ("assembly", assemblyPath);
        try
        {
            var scripts = context.LoadFromAssemblyPath(assemblyPath);
            var references = new List<Assembly>();
            foreach (var reference in referencePaths)
            {
                (kind, path) = ("reference", reference);
                references.Add(context.LoadReference(reference));
            }

            return (new ScriptChecker(context, scripts, references, imports), null);
        }
        catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            context.Unload();
            return (null, $"The {kind} '{path}' could not be loaded: {exception.Message}");
        }
    }

    /// <summary>
    /// The context and result types of a script class, read from the compiled assembly. Returns the types, or the
    /// problem that prevents reading them.
    /// </summary>
    /// <param name="className">The name of the script class.</param>
    /// <param name="problem">When no types are returned, why.</param>
    public (Type Context, Type Result)? TypesOf(string className, out string? problem)
    {
        problem = null;
        try
        {
            // Throwing, so that a class whose dependencies do not load is not taken for a missing class.
            var type = scripts.GetType(className, throwOnError: true)!;
            if (type.BaseType is { IsGenericType: true } baseType &&
                BaseClasses.Contains(baseType.GetGenericTypeDefinition().FullName, StringComparer.Ordinal))
            {
                var arguments = baseType.GetGenericArguments();
                return (arguments[0], arguments[1]);
            }
        }
        catch (TypeLoadException)
        {
            // The class is not in the assembly.
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException)
        {
            problem = $"The types of the script class '{className}' could not be loaded, because an assembly that '{AssemblyFileName}' " +
                $"depends on is missing: the dependencies of '{AssemblyFileName}' must be in the same folder as it ({exception.Message})";
            return null;
        }

        problem = $"The script class '{className}' is not in '{AssemblyFileName}' as a class deriving from " +
            "Script<TContext, TResult> or AsyncScript<TContext, TResult>: build the project of the scripts, then run the tool again";
        return null;
    }

    /// <summary>Compiles a script as the engine compiles it, and returns its compile errors.</summary>
    /// <param name="code">The text of the script.</param>
    /// <param name="contextType">The type of the context.</param>
    /// <param name="resultType">The type of the result.</param>
    public IReadOnlyList<ScriptError> Check(string code, Type contextType, Type resultType)
    {
        try
        {
            compiler.Compile(code, contextType, resultType, CancellationToken.None);
            return [];
        }
        catch (ScriptCompilationException exception)
        {
            return exception.Errors;
        }
    }

    /// <summary>
    /// The types that the assembly of the scripts declares outside any namespace and that are not script classes,
    /// when the engine does not reference that assembly; otherwise none.
    /// </summary>
    /// <param name="used">The context and result types of the scripts of the run.</param>
    /// <remarks>
    /// In a script class, such a type is in scope, and it wins over a type of the same name that a <c>using</c>
    /// directive brings in. A script compiled without the assembly of the scripts cannot see it, so the same name can
    /// bind to the other type, and the script would mean something other than the class.
    /// </remarks>
    public IReadOnlyList<string> UnseenTypes(IEnumerable<(Type Context, Type Result)> used)
    {
        var referenced = new HashSet<Assembly>(references);
        foreach (var (contextType, resultType) in used)
        {
            AddAssembliesOf(contextType, referenced);
            AddAssembliesOf(resultType, referenced);
        }

        if (referenced.Contains(scripts))
        {
            return [];
        }

        Type[] types;
        try
        {
            types = scripts.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.OfType<Type>().ToArray();
        }

        return types
            .Where(type => !type.IsNested && string.IsNullOrEmpty(type.Namespace) && !IsCompilerGenerated(type) && !IsScriptType(type))
            .Select(NameOf)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // The assemblies the engine references for a context or result type, as it finds them.
    private static void AddAssembliesOf(Type type, HashSet<Assembly> assemblies)
    {
        if (type.HasElementType)
        {
            AddAssembliesOf(type.GetElementType()!, assemblies);
            return;
        }

        assemblies.Add(type.Assembly);
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                AddAssembliesOf(argument, assemblies);
            }
        }
    }

    private static bool IsCompilerGenerated(Type type) =>
        type.Name.StartsWith('<')
        || type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

    // A script class, or one of the two base classes. A type whose base types do not load counts as one, so that it is
    // not reported for a reason that is not its own.
    private static bool IsScriptType(Type type)
    {
        try
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                if (current.IsGenericType && BaseClasses.Contains(current.GetGenericTypeDefinition().FullName, StringComparer.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception) when (exception is TypeLoadException or IOException or BadImageFormatException)
        {
            return true;
        }
    }

    // The name as written in C#: Box<T> for Box`1.
    private static string NameOf(Type type)
    {
        if (!type.IsGenericTypeDefinition)
        {
            return type.Name;
        }

        var tick = type.Name.IndexOf('`');
        return $"{(tick < 0 ? type.Name : type.Name[..tick])}<{string.Join(", ", type.GetGenericArguments().Select(argument => argument.Name))}>";
    }

    /// <summary>Unloads the assemblies, so that their files are released once nothing uses their types.</summary>
    public void Dispose() => context.Unload();

    /// <summary>
    /// Loads the assembly of the scripts and what it depends on from its own folder, apart from the tool's assemblies.
    /// The .NET assemblies come from the runtime the tool runs on.
    /// </summary>
    private sealed class ScriptLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver? resolver;
        private readonly string folder;
        private readonly Dictionary<string, string> references = new(StringComparer.OrdinalIgnoreCase);

        public ScriptLoadContext(string assemblyPath)
            : base("ScriptBeam.Authoring.Tool scripts", isCollectible: true)
        {
            folder = Path.GetDirectoryName(assemblyPath)!;
            try
            {
                resolver = new AssemblyDependencyResolver(assemblyPath);
            }
            catch (InvalidOperationException)
            {
                // Without the information of the build, dependencies are looked for in the folder of the assembly.
                resolver = null;
            }
        }

        /// <summary>
        /// Loads a configured reference. An assembly of the same name already loaded, as a dependency of the scripts,
        /// is used instead.
        /// </summary>
        public Assembly LoadReference(string path)
        {
            var name = AssemblyName.GetAssemblyName(path);
            if (Assemblies.FirstOrDefault(loaded => string.Equals(loaded.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                return existing;
            }

            references[name.Name!] = path;
            return LoadFromAssemblyPath(path);
        }

        protected override Assembly? Load(AssemblyName name)
        {
            foreach (var path in Candidates(name))
            {
                if (path is not null && File.Exists(path))
                {
                    return LoadFromAssemblyPath(path);
                }
            }

            return null;
        }

        private IEnumerable<string?> Candidates(AssemblyName name)
        {
            yield return resolver?.ResolveAssemblyToPath(name);
            yield return Path.Combine(folder, name.Name + ".dll");
            yield return name.Name is not null && references.TryGetValue(name.Name, out var reference) ? reference : null;
        }
    }
}
