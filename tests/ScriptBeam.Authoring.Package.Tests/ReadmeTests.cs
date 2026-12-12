using System.Text.RegularExpressions;
using ScriptBeam.Authoring.Package.Tests.Fixtures;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

// Proves the blocks of README.md named package/..., which need the packed package: the tests of the engine prove the
// other blocks.
[Trait("Category", "Package")]
public class ReadmeTests
{
    private const string Readme = "README.md";

    private const string PackageBlocks = "package/";

    // The context types of the README's section on script classes: the quick start's types with the delegates of
    // "The context object", in the namespace Shop.
    private const string Contracts = """
        using System;
        using System.Threading.Tasks;

        namespace Shop;

        public class Order
        {
            public string Id { get; init; } = "";

            public decimal Total { get; init; }
        }

        public class Customer
        {
            public string Id { get; init; } = "";

            public string Country { get; init; } = "";
        }

        public class DiscountContext
        {
            public Order Order { get; init; } = new();

            public Customer Customer { get; init; } = new();

            public Func<string, decimal> RateFor { get; init; } = _ => 0m;

            public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

            public Action<string> Log { get; init; } = _ => { };
        }
        """;

    [Fact]
    public void Every_package_block_of_the_readme_has_a_test_and_every_test_a_block()
    {
        var marked = DocExamples.BlocksIn(Readme)
            .Where(block => block.Kind != "none" && block.Name.StartsWith(PackageBlocks, StringComparison.Ordinal))
            .Select(block => block.Name)
            .ToList();

        Assert.NotEmpty(marked);
        Assert.Equal(marked.Count, marked.Distinct().Count());
        Assert.Equal(marked.Order(StringComparer.Ordinal), DocExamples.TestedIn(typeof(ReadmeTests)).Order(StringComparer.Ordinal));
    }

    // The solution of the README's "Setting up": the project file of the scripts as the README writes it, and the two
    // script classes of the README in the folders the README gives them.
    [Fact]
    [DocExample("package/project-file")]
    public void The_project_file_of_the_readme_generates_the_scripts_of_the_readme()
    {
        var projectFile = DocExamples.Example(Readme, "package/project-file");
        var version = Regex.Match(projectFile, "<PackageReference Include=\"ScriptBeam\\.Authoring\" Version=\"([^\"]*)\"").Groups[1].Value;
        Assert.True(
            version == PackageFeed.Instance.Version,
            $"The project file of the README references version '{version}' of ScriptBeam.Authoring, and the package is version '{PackageFeed.Instance.Version}'.");

        using var solution = new TestSolution();
        solution.Write("Shop.Contracts/Shop.Contracts.csproj", ShopSources.LibraryProject);
        solution.Write("Shop.Contracts/Shop.cs", Contracts);
        solution.Write("Shop.Scripts/Shop.Scripts.csproj", projectFile);
        solution.WriteScript("Orders/Discount.cs", DocExamples.Example(Readme, "script-class"));
        solution.WriteScript("QuickDiscount.cs", DocExamples.Example(Readme, "script-class-expression"));

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Contains(" 0 Warning(s)", build.Output);
        Assert.Equal(["Orders/Discount.csx", "QuickDiscount.csx"], TestSolution.Files(solution.OutputFolder));
        Assert.Equal(DocExamples.Script(Readme, "script-class-generated") + "\n", solution.ReadOutput("Orders/Discount.csx"));
        Assert.Equal(DocExamples.Script(Readme, "script-class-expression-generated") + "\n", solution.ReadOutput("QuickDiscount.csx"));
    }
}
