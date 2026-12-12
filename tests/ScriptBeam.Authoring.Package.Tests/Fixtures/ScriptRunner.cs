using System.Globalization;
using System.Security;

namespace ScriptBeam.Authoring.Package.Tests.Fixtures;

/// <summary>
/// Runs a generated script in the real engine, against a sample context of the shop of a test solution.
/// </summary>
/// <remarks>
/// The script runs in a process of its own: a small program of the test solution that references the shop and the
/// engine assemblies the tests are built with. The engine compiles against the file of the context assembly, so the
/// shop has to be loaded from its file; in a process of its own, no file stays in use once the run ends, and the
/// test solution can be deleted.
/// </remarks>
public static class ScriptRunner
{
    private const string Project = "Shop.Runner/Shop.Runner.csproj";

    // The assemblies of the engine, beside the assembly of the tests.
    private static readonly string[] EngineAssemblies =
        ["ScriptBeam", "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp", "Microsoft.Extensions.Caching.Abstractions", "Microsoft.Extensions.Primitives"];

    /// <summary>
    /// Runs a generated script against <c>Shop.SampleContexts.&lt;sample&gt;()</c>, with the engine's default imports and
    /// these, and returns its result.
    /// </summary>
    /// <param name="solution">The test solution, built.</param>
    /// <param name="script">The path of the generated script, relative to the output folder.</param>
    /// <param name="sample">The name of the sample context.</param>
    /// <param name="imports">Namespaces the engine imports in addition to its defaults.</param>
    public static decimal Run(TestSolution solution, string script, string sample, params string[] imports)
    {
        var program = Path.Combine(solution.Root, "Shop.Runner", "bin", "Debug", "net10.0", "Shop.Runner.dll");
        if (!File.Exists(program))
        {
            Write(solution);
            DotNet.Run(solution.Root, "build", Path.Combine(solution.Root, Project), "--disable-build-servers", "-nologo", "-tl:off", "-v:minimal")
                .AssertExitCode(0);
        }

        var result = DotNet.Run(solution.Root, [program, Path.Combine(solution.OutputFolder, script), sample, .. imports]);
        result.AssertExitCode(0);
        return decimal.Parse(result.Output.Trim(), CultureInfo.InvariantCulture);
    }

    private static void Write(TestSolution solution)
    {
        var references = string.Join(
            Environment.NewLine,
            EngineAssemblies.Select(name => $"""    <Reference Include="{SecurityElement.Escape(Path.Combine(AppContext.BaseDirectory, name + ".dll"))}" />"""));
        solution.Write(Project, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\Shop\Shop.csproj" />
            {references}
              </ItemGroup>
            </Project>
            """);
        solution.Write("Shop.Runner/Program.cs", """
            using System.Globalization;
            using ScriptBeam;
            using Shop;

            // Arguments: the path of the script, the name of the sample context, the namespaces to import.
            var context = args[1] switch
            {
                "VipOrder" => SampleContexts.VipOrder(),
                "BlockedOrder" => SampleContexts.BlockedOrder(),
                _ => throw new ArgumentException($"No sample context is named '{args[1]}'."),
            };
            var options = new ScriptEngineOptions();
            foreach (var import in args.Skip(2))
            {
                options.Imports.Add(import);
            }

            var result = await new ScriptEngine(options).RunAsync<DiscountContext, decimal>(File.ReadAllText(args[0]), context);
            Console.WriteLine(result.ToString(CultureInfo.InvariantCulture));
            """);
    }
}
