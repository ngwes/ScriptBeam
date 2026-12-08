using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace ScriptBeam.Internal;

/// <summary>
/// Compiles script text into a <see cref="CompiledScript"/>.
/// </summary>
internal sealed class ScriptCompiler
{
    /// <summary>
    /// The start of the name of every compiled script assembly.
    /// </summary>
    public const string AssemblyNamePrefix = "script_";

    private const string ScriptPath = "script.csx";

    private static readonly CSharpParseOptions ParseOptions =
        new(kind: SourceCodeKind.Script, languageVersion: LanguageVersion.Latest);

    private static readonly EmitOptions EmitOptions = new(debugInformationFormat: DebugInformationFormat.PortablePdb);

    private readonly ReferenceSet references;
    private readonly CSharpCompilationOptions compilationOptions;
    private readonly bool emitDebugInformation;

    public ScriptCompiler(ReferenceSet references, IEnumerable<string> imports, bool emitDebugInformation)
    {
        this.references = references;
        compilationOptions = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            usings: imports.ToArray(),
            optimizationLevel: OptimizationLevel.Release);
        this.emitDebugInformation = emitDebugInformation;
    }

    public CompiledScript Compile(string code, Type contextType, Type resultType, CancellationToken cancellationToken)
    {
        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions, ScriptPath, Encoding.UTF8, cancellationToken);
        var compilation = CSharpCompilation.CreateScriptCompilation(
            AssemblyNamePrefix + Guid.NewGuid().ToString("N"),
            tree,
            references.For(contextType, resultType),
            compilationOptions,
            previousScriptCompilation: null,
            returnType: resultType,
            globalsType: contextType);

        using var pe = new MemoryStream();
        using var pdb = emitDebugInformation ? new MemoryStream() : null;
        var emit = compilation.Emit(pe, pdb, options: EmitOptions, cancellationToken: cancellationToken);
        if (!emit.Success)
        {
            throw new ScriptCompilationException(emit.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(ToError)
                .ToArray());
        }

        var entry = compilation.GetEntryPoint(cancellationToken)!;
        return new CompiledScript(pe.ToArray(), pdb?.ToArray(), entry.ContainingType.MetadataName, entry.MetadataName);
    }

    private static ScriptError ToError(Diagnostic diagnostic)
    {
        var start = diagnostic.Location.GetLineSpan().StartLinePosition;
        return new ScriptError(start.Line + 1, start.Character + 1, diagnostic.Id, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
