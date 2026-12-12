using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ScriptBeam.Authoring;
using ScriptBeam.Authoring.Tool;
using ScriptBeam.Tests.Fixtures;
using Shop;
using Customer = Shop.Customer;
using Order = Shop.Order;

namespace ScriptBeam.Tests.Docs;

// Proves the section of README.md on scripts written as C# classes. Each script class of the README is compiled with
// the source generator, as the project of the scripts compiles it; the tool turns the README's .cs block into exactly
// the README's .csx block; and that script runs in the engine with the results the README states.
[Collection(MemoryCollection.Name)]
public class ReadmeScriptClassTests
{
    private const string Readme = "README.md";

    // Where the README puts the .cs files, under the folder of the scripts.
    private const string DiscountFile = "Orders/Discount.cs";
    private const string QuickDiscountFile = "QuickDiscount.cs";

    [Fact]
    [DocExample("script-class")]
    [DocExample("script-class-generated")]
    public async Task Script_class()
    {
        using var project = new ScriptsProject();
        project.Write(DiscountFile, DocExamples.Example(Readme, "script-class"));
        project.Build();

        var run = project.RunTool();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(DocExamples.Script(Readme, "script-class-generated") + "\n", project.ReadOutput("Orders/Discount.csx"));

        var engine = new ScriptEngine();
        var script = project.ReadOutput("Orders/Discount.csx");
        var log = new List<string>();
        DiscountContext Context(decimal total, bool blocked) => new()
        {
            Order = new Order { Id = "o-1", Total = total },
            Customer = new Customer { Id = "c-42", Country = "IT" },
            RateFor = country => country == "IT" ? 0.10m : 0m,
            IsBlockedAsync = async _ =>
            {
                await Task.Yield();
                return blocked;
            },
            Log = log.Add,
        };

        Assert.Equal(120.00m, await engine.RunAsync<DiscountContext, decimal>(script, Context(1200m, blocked: false)));
        Assert.Equal(0m, await engine.RunAsync<DiscountContext, decimal>(script, Context(800m, blocked: false)));
        Assert.Empty(log);
        Assert.Equal(0m, await engine.RunAsync<DiscountContext, decimal>(script, Context(1200m, blocked: true)));
        Assert.Equal(["Customer c-42 is blocked"], log);
    }

    [Fact]
    [DocExample("script-class-expression")]
    [DocExample("script-class-expression-generated")]
    public async Task Script_class_with_an_expression_body()
    {
        using var project = new ScriptsProject();
        project.Write(QuickDiscountFile, DocExamples.Example(Readme, "script-class-expression"));
        project.Build();

        var run = project.RunTool();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(DocExamples.Script(Readme, "script-class-expression-generated") + "\n", project.ReadOutput("QuickDiscount.csx"));

        var engine = new ScriptEngine();
        var script = project.ReadOutput("QuickDiscount.csx");
        Assert.Equal(120.00m, await engine.RunAsync<DiscountContext, decimal>(script, new DiscountContext { Order = new Order { Total = 1200m } }));
        Assert.Equal(0m, await engine.RunAsync<DiscountContext, decimal>(script, new DiscountContext { Order = new Order { Total = 800m } }));
    }

    // The lines the README shows for a run of the tool over both script classes, then for a second run.
    [Fact]
    public void Output_of_the_tool()
    {
        using var project = new ScriptsProject();
        project.Write(DiscountFile, DocExamples.Example(Readme, "script-class"));
        project.Write(QuickDiscountFile, DocExamples.Example(Readme, "script-class-expression"));
        project.Build();

        var first = project.RunTool();
        var second = project.RunTool();

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(
            [
                "Orders/Discount.cs -> Orders/Discount.csx (written)",
                "QuickDiscount.cs -> QuickDiscount.csx (written)",
                "2 script(s) generated and checked.",
            ],
            first.Lines);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(
            [
                "Orders/Discount.cs -> Orders/Discount.csx (unchanged)",
                "QuickDiscount.cs -> QuickDiscount.csx (unchanged)",
                "2 script(s) generated and checked.",
            ],
            second.Lines);
    }

    [Fact]
    public void The_usage_of_the_tool_is_the_one_in_the_readme() =>
        Assert.Contains("```text\n" + ToolOptions.Usage.ReplaceLineEndings("\n") + "\n```\n", Repo.Read(Readme).ReplaceLineEndings("\n"), StringComparison.Ordinal);

    [Fact]
    public void The_table_of_error_codes_lists_every_code_of_the_generator_and_of_the_tool()
    {
        var inSources = new[] { "src/ScriptBeam.Authoring", "src/ScriptBeam.Authoring.Tool" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Repo.Root, folder), "*.cs", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"\bSB[AT]\d{3}\b").Select(match => match.Value))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        var inReadme = Repo.Read(Readme)
            .Split('\n')
            .Select(line => Regex.Match(line, @"^\|\s*`(SB[AT]\d{3})`\s*\|"))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .ToList();

        Assert.NotEmpty(inSources);
        Assert.Equal(inReadme.Count, inReadme.Distinct().Count());
        Assert.Equal(inSources, inReadme.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_table_of_settings_lists_every_setting_of_the_package_with_its_kind()
    {
        var inReadme = Repo.Read(Readme)
            .Split('\n')
            .Select(line => Regex.Match(line, @"^\|\s*`([^`]+)`\s*\|\s*(property|item)\s*\|"))
            .Where(match => match.Success)
            .Select(match => $"{match.Groups[1].Value} {match.Groups[2].Value}")
            .ToList();

        var inPackage = SettingsOfThePackage();

        Assert.NotEmpty(inPackage);
        Assert.Equal(inReadme.Count, inReadme.Distinct().Count());
        Assert.Equal(inPackage, inReadme.Order(StringComparer.Ordinal));
    }

    // Every setting that a project referencing the package can give, as "Name kind", read from the MSBuild files of the
    // package: the ScriptBeam... properties and items that the files read, set or declare. Names that start with an
    // underscore are private to the files, and comments are left out.
    private static List<string> SettingsOfThePackage()
    {
        var build = Path.Combine(Repo.Root, "src", "ScriptBeam.Authoring", "build");
        var text = string.Concat(new[] { "ScriptBeam.Authoring.props", "ScriptBeam.Authoring.targets" }
            .Select(file => Regex.Replace(File.ReadAllText(Path.Combine(build, file)), "<!--.*?-->", "", RegexOptions.Singleline)));

        var items = Regex.Matches(text, @"@\((ScriptBeam\w+)").Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var properties = Regex.Matches(text, @"\$\((ScriptBeam\w+)|<(ScriptBeam\w+)[\s>/]")
            .Select(match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value)
            .Where(name => !items.Contains(name));

        return items.Select(name => name + " item")
            .Concat(properties.Select(name => name + " property"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsBuildOutput(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("bin") || parts.Contains("obj");
    }

    private sealed record ToolRun(int ExitCode, string[] Lines);

    // A project of scripts on disk: its folder of .cs files, its compiled assembly, and the output folder of the tool.
    private sealed class ScriptsProject : IDisposable
    {
        private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

        private readonly string root = Path.Combine(Path.GetTempPath(), "ScriptBeam.Tests", Guid.NewGuid().ToString("N"));

        private string Scripts => Path.Combine(root, "Scripts");

        private string Output => Path.Combine(root, "scripts-out");

        private string AssemblyPath => Path.Combine(root, "bin", "Shop.Scripts.dll");

        public void Write(string relativePath, string text)
        {
            var path = Path.Combine(Scripts, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        public string ReadOutput(string relativePath) => File.ReadAllText(Path.Combine(Output, relativePath));

        // Compiles the .cs files with the generator, as a project that references the package and the project of the
        // context types does, nullable enabled and every warning an error, and writes the assembly.
        public void Build()
        {
            // The package adds global usings for the namespace of the base classes and for the engine's default imports.
            var globalUsings = string.Join("\n", new[] { "ScriptBeam.Authoring" }.Concat(new ScriptEngineOptions().Imports).Select(name => $"global using {name};"));
            var trees = Directory.EnumerateFiles(Scripts, "*.cs", SearchOption.AllDirectories)
                .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), ParseOptions, path))
                .Append(CSharpSyntaxTree.ParseText(globalUsings, ParseOptions, "GlobalUsings.g.cs"));
            var compilation = CSharpCompilation.Create(
                "Shop.Scripts",
                trees,
                FrameworkReferences().Append(MetadataReference.CreateFromFile(typeof(DiscountContext).Assembly.Location)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable,
                    generalDiagnosticOption: ReportDiagnostic.Error));

            GeneratorDriver driver = CSharpGeneratorDriver.Create([new ScriptAuthoringGenerator().AsSourceGenerator()], parseOptions: ParseOptions);
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);
            Assert.Empty(generatorDiagnostics);

            Directory.CreateDirectory(Path.GetDirectoryName(AssemblyPath)!);
            using var stream = File.Create(AssemblyPath);
            var emit = output.Emit(stream);
            var problems = emit.Diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning).ToList();
            Assert.True(emit.Success && problems.Count == 0, "The script classes do not compile cleanly:\n" + string.Join("\n", problems));
        }

        public ToolRun RunTool()
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var exitCode = CommandLineTool.Run(["--input", Scripts, "--output", Output, "--assembly", AssemblyPath], output, error);
            Assert.True(error.ToString().Length == 0, error.ToString());
            var text = output.ToString().ReplaceLineEndings("\n").TrimEnd('\n');
            return new ToolRun(exitCode, text.Length == 0 ? [] : text.Split('\n'));
        }

        public void Dispose()
        {
            // The tool unloads the assembly of the scripts; its file is released once the collector has run.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                try
                {
                    if (Directory.Exists(root))
                    {
                        Directory.Delete(root, recursive: true);
                    }

                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }

        private static IEnumerable<MetadataReference> FrameworkReferences()
        {
            var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
            return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
                .Select(path => MetadataReference.CreateFromFile(path));
        }
    }
}
