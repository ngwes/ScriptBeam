using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring.Tests.Fixtures;

/// <summary>
/// Runs <see cref="ScriptAuthoringGenerator"/> over an in-memory compilation and keeps what it produced.
/// </summary>
internal sealed class GeneratorRun
{
    public static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    // Nullable on, every warning of every warning wave on, and every warning an error: the strictest a project can be.
    public static readonly CSharpCompilationOptions CompilationOptions = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            generalDiagnosticOption: ReportDiagnostic.Error)
        .WithWarningLevel(9999);

    private static readonly Lazy<MetadataReference[]> Framework = new(() =>
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        return trusted
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
    });

    private GeneratorRun(GeneratorDriver driver, Compilation input, Compilation output, ImmutableArray<Diagnostic> diagnostics)
    {
        Driver = driver;
        Input = input;
        Output = output;
        GeneratorDiagnostics = diagnostics;
    }

    /// <summary>The driver after the run; running it again shows what the generator reuses.</summary>
    public GeneratorDriver Driver { get; }

    /// <summary>The compilation the generator ran on.</summary>
    public Compilation Input { get; }

    /// <summary>The compilation with the generated sources added.</summary>
    public Compilation Output { get; }

    /// <summary>The diagnostics reported by the generator.</summary>
    public ImmutableArray<Diagnostic> GeneratorDiagnostics { get; }

    /// <summary>The run result of the generator, with the steps it tracked.</summary>
    public GeneratorRunResult Result => Driver.GetRunResult().Results.Single();

    /// <summary>The hint names of the generated sources.</summary>
    public IReadOnlyList<string> HintNames => Result.GeneratedSources.Select(source => source.HintName).ToArray();

    /// <summary>The warnings and errors of the compilation with the generated sources.</summary>
    public IReadOnlyList<Diagnostic> CompilationProblems =>
        Output.GetDiagnostics().Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning).ToArray();

    public static MetadataReference[] FrameworkReferences => Framework.Value;

    public static GeneratorRun For(params string[] sources) => For(sources, []);

    public static GeneratorRun For(
        string[] sources,
        MetadataReference[] references,
        CSharpParseOptions? parseOptions = null,
        CSharpCompilationOptions? compilationOptions = null)
    {
        parseOptions ??= ParseOptions;
        var compilation = CSharpCompilation.Create(
            "Scripts",
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, parseOptions, path: $"Source{index}.cs")),
            FrameworkReferences.Concat(references),
            compilationOptions ?? CompilationOptions);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ScriptAuthoringGenerator().AsSourceGenerator()],
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        return Run(driver, compilation);
    }

    /// <summary>Runs the same driver again, on <paramref name="compilation"/>.</summary>
    public GeneratorRun RunAgain(Compilation compilation) => Run(Driver, compilation);

    /// <summary>The text of the generated source with the given hint name.</summary>
    public string Source(string hintName) =>
        Result.GeneratedSources.Single(source => source.HintName == hintName).SourceText.ToString();

    /// <summary>Fails with the problems of the compilation when it has any.</summary>
    public void AssertCompilesCleanly()
    {
        var problems = CompilationProblems;
        Assert.True(problems.Count == 0, "The compilation has problems:\n" + string.Join("\n", problems));
        Assert.Empty(GeneratorDiagnostics);
    }

    /// <summary>The ids of the errors of the compilation with the generated sources.</summary>
    public IReadOnlyList<string> ErrorIds =>
        Output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.Id).ToArray();

    private static GeneratorRun Run(GeneratorDriver driver, Compilation compilation)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return new GeneratorRun(driver, compilation, output, diagnostics);
    }
}
