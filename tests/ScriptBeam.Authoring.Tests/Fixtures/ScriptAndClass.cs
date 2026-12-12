using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring.Tests.Fixtures;

/// <summary>
/// Compiles the same code twice against a context: once as a script compilation whose globals type is the context and
/// whose imports are the engine's default imports, and once as the body of <c>Run</c> in a script class.
/// </summary>
/// <remarks>
/// Unlike the engine, which compiles scripts with nullable analysis off and fails only on errors, both sides here use the
/// same strict options: nullable enabled, every warning wave on and every warning an error. Comparing under the same
/// strict options shows where the class and the script bind or analyse a member differently, including in nullable
/// analysis and obsolete warnings, which the engine's options would hide. The script body is compiled inside a block,
/// so that its variables are locals as in <c>Run</c>, not fields of the script.
/// </remarks>
internal sealed class ScriptAndClass
{
    private static readonly string[] EngineImports = ["System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks"];

    private ScriptAndClass(IReadOnlyList<string> scriptErrors, GeneratorRun classRun)
    {
        ScriptErrors = scriptErrors;
        ClassRun = classRun;
    }

    /// <summary>The ids of the errors of the script.</summary>
    public IReadOnlyList<string> ScriptErrors { get; }

    /// <summary>The run of the generator over the script class.</summary>
    public GeneratorRun ClassRun { get; }

    /// <summary>The ids of the errors of the project with the script class, including those of the generator.</summary>
    public IReadOnlyList<string> ClassErrors =>
        ClassRun.CompilationProblems.Concat(ClassRun.GeneratorDiagnostics).Select(problem => problem.Id).Distinct().Order().ToArray();

    /// <summary>
    /// Compiles <paramref name="body"/> as a script and as the body of <c>Run</c>.
    /// </summary>
    /// <param name="context">Source of the context type, compiled into an assembly of its own with the example shop domain.</param>
    /// <param name="contextType">The full name of the context type.</param>
    /// <param name="resultType">The type the script returns.</param>
    /// <param name="body">Statements ending with a <c>return</c>.</param>
    /// <param name="usings">Using directives written above the script and above the class.</param>
    /// <param name="contextOptions">Options of the compilation of the context; nullable enabled by default.</param>
    public static ScriptAndClass Compile(
        string context,
        string contextType,
        Type resultType,
        string body,
        string usings = "using Shop;",
        CSharpCompilationOptions? contextOptions = null)
    {
        var image = Emit(context, contextOptions);
        var reference = MetadataReference.CreateFromImage(image);

        var loadContext = new AssemblyLoadContext("context", isCollectible: true);
        try
        {
            var globalsType = loadContext.LoadFromStream(new MemoryStream(image)).GetType(contextType, throwOnError: true)!;
            var script = CSharpCompilation.CreateScriptCompilation(
                "script",
                // In a block, so that its variables are locals as in Run, not fields of the script.
                CSharpSyntaxTree.ParseText(usings + "\n{\n" + body + "\n}", GeneratorRun.ParseOptions.WithKind(SourceCodeKind.Script), "script.csx"),
                GeneratorRun.FrameworkReferences.Append(reference),
                GeneratorRun.CompilationOptions.WithUsings(EngineImports),
                previousScriptCompilation: null,
                returnType: resultType,
                globalsType: globalsType);
            var scriptErrors = script.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.Id)
                .Distinct()
                .Order()
                .ToArray();

            var result = "global::" + resultType.FullName;
            var classRun = GeneratorRun.For(
                [Shop.EngineImports, $$"""
                {{usings}}

                partial class Probe : Script<global::{{contextType}}, {{result}}>
                {
                    protected override {{result}} Run()
                    {
                {{body}}
                    }
                }
                """],
                [reference]);

            return new ScriptAndClass(scriptErrors, classRun);
        }
        finally
        {
            loadContext.Unload();
        }
    }

    /// <summary>Fails unless the script and the class both compile cleanly.</summary>
    public void AssertBothCompile()
    {
        Assert.True(ScriptErrors.Count == 0, "The script does not compile: " + string.Join(", ", ScriptErrors));
        Assert.True(ClassErrors.Count == 0, "The class does not compile:\n" + string.Join("\n", ClassRun.CompilationProblems.Concat(ClassRun.GeneratorDiagnostics)));
    }

    /// <summary>Fails unless the script and the class report the same errors, and at least one.</summary>
    public void AssertBothFailWithSameErrors()
    {
        Assert.NotEmpty(ScriptErrors);
        Assert.Equal(ScriptErrors, ClassErrors);
    }

    /// <summary>Fails unless the script and the class both fail to compile.</summary>
    public void AssertBothFail()
    {
        Assert.NotEmpty(ScriptErrors);
        Assert.NotEmpty(ClassErrors);
    }

    /// <summary>The source of the context file generated for the script class.</summary>
    public string GeneratedSource => ClassRun.Source("Probe.Context.g.cs");

    private static byte[] Emit(string context, CSharpCompilationOptions? options)
    {
        var compilation = CSharpCompilation.Create(
            "Context",
            [
                CSharpSyntaxTree.ParseText(Shop.Domain, GeneratorRun.ParseOptions),
                CSharpSyntaxTree.ParseText(
                    "global using System; global using System.Threading.Tasks; global using System.Collections.Generic; global using System.Diagnostics; global using System.Diagnostics.CodeAnalysis; " +
                    "global using System.Runtime.CompilerServices; global using System.Linq; global using System.Threading;",
                    GeneratorRun.ParseOptions),
                CSharpSyntaxTree.ParseText(context, GeneratorRun.ParseOptions),
            ],
            GeneratorRun.FrameworkReferences,
            options ?? new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, "The context does not compile:\n" + string.Join("\n", emitted.Diagnostics));
        return image.ToArray();
    }
}
