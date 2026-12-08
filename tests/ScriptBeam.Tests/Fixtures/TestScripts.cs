using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using ScriptBeam.Internal;

namespace ScriptBeam.Tests.Fixtures;

// Compiles and runs scripts for tests, independently of the library's compiler and executor.
internal static class TestScripts
{
    private static readonly string[] Imports = ["System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks"];

    private static readonly Lazy<string[]> FrameworkPaths = new(() =>
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        return trusted
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.Ordinal))
            .ToArray();
    });

    public static CompiledScript Compile<TContext, TResult>(string code, bool debug = false)
    {
        var tree = CSharpSyntaxTree.ParseText(
            code,
            new CSharpParseOptions(kind: SourceCodeKind.Script, languageVersion: LanguageVersion.Latest),
            path: "script.csx",
            encoding: Encoding.UTF8);

        var references = FrameworkPaths.Value
            .Append(typeof(TContext).Assembly.Location)
            .Append(typeof(TResult).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.CreateScriptCompilation(
            ScriptCompiler.AssemblyNamePrefix + Guid.NewGuid().ToString("N"),
            tree,
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                usings: Imports,
                optimizationLevel: OptimizationLevel.Release),
            previousScriptCompilation: null,
            returnType: typeof(TResult),
            globalsType: typeof(TContext));

        using var pe = new MemoryStream();
        using var pdb = debug ? new MemoryStream() : null;
        var emit = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        if (!emit.Success)
        {
            var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);
            throw new InvalidOperationException("The test script does not compile: " + string.Join("; ", errors));
        }

        var entry = compilation.GetEntryPoint(CancellationToken.None)!;
        return new CompiledScript(pe.ToArray(), pdb?.ToArray(), entry.ContainingType.MetadataName, entry.MetadataName);
    }

    public static async Task<TResult> RunAsync<TResult>(CompiledScript script, object context)
    {
        var loadContext = new AssemblyLoadContext("ScriptBeam.Tests.Helper", isCollectible: true);
        try
        {
            return await Start<TResult>(loadContext, script, context);
        }
        finally
        {
            loadContext.Unload();
        }
    }

    // Keeps the assembly, the method and the delegate out of the state machine of RunAsync.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<TResult> Start<TResult>(AssemblyLoadContext loadContext, CompiledScript script, object context)
    {
        using var pe = new MemoryStream(script.Assembly);
        using var pdb = script.Pdb is null ? null : new MemoryStream(script.Pdb);
        var assembly = loadContext.LoadFromStream(pe, pdb);
        var method = assembly.GetType(script.EntryTypeName, throwOnError: true)!
            .GetMethod(script.EntryMethodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        var run = method.CreateDelegate<Func<object[], Task<TResult>>>();
        return run([context, null!]);
    }
}
