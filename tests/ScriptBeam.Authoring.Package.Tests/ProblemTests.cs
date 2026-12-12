using ScriptBeam.Authoring.Package.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

[Trait("Category", "Package")]
public class ProblemTests
{
    [Fact]
    public void A_class_that_does_not_compile_as_a_script_fails_the_build_at_its_line_and_column_and_nothing_is_written()
    {
        // With the implicit usings of the SDK, File is in scope in the class; the engine does not import System.IO.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(
            properties: $"<ScriptBeamOutputFolder>{TestSolution.DefaultOutputSetting}</ScriptBeamOutputFolder>",
            implicitUsings: true);
        solution.WriteScript("Discount.cs", ShopSources.Discount);
        var path = solution.WriteScript("Audited.cs", """
            using Shop;

            partial class Audited : Script<DiscountContext, bool>
            {
                protected override bool Run() => File.Exists(Customer.Id);
            }
            """);

        var build = solution.Build();

        build.AssertFailed();
        build.AssertLine(line => line.StartsWith($"{path}(5,38): error CS0103: ", StringComparison.Ordinal)
            && line.Contains("[the generated script does not compile: Audited.csx, line 4]", StringComparison.Ordinal));
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void A_rule_of_the_tool_broken_by_a_class_fails_the_build_at_its_line_and_column()
    {
        using var solution = new TestSolution();
        var path = solution.WriteScript("SelfDiscount.cs", """
            using Shop;

            partial class SelfDiscount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => this.Order.Total * 0.10m;
            }
            """);

        var build = solution.Build();

        build.AssertFailed();
        build.AssertLine(line => line.StartsWith($"{path}(5,41): error SBT006: ", StringComparison.Ordinal));
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void A_failed_build_keeps_the_scripts_of_the_last_good_one()
    {
        using var solution = new TestSolution();
        solution.WriteScript("Discount.cs", ShopSources.Discount);
        var good = solution.Build();
        good.AssertExitCode(0);
        var before = TestSolution.Snapshot(solution.OutputFolder);

        solution.WriteScript("Discount.cs", ShopSources.Discount.Replace("0.10m", "0.20m", StringComparison.Ordinal));
        solution.WriteScript("Broken.cs", """
            using Shop;

            partial class Broken : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => base.GetHashCode();
            }
            """);
        var bad = solution.Build();

        bad.AssertFailed();
        var after = TestSolution.Snapshot(solution.OutputFolder);
        Assert.Equal(before.Keys, after.Keys);
        Assert.Equal(before["Discount.csx"].Bytes, after["Discount.csx"].Bytes);
    }

    [Fact]
    public void An_output_folder_the_tool_refuses_fails_the_build_with_the_reason()
    {
        // Inside the folder of the script classes.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: "<ScriptBeamOutputFolder>Scripts/out</ScriptBeamOutputFolder>");
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build();

        build.AssertFailed();
        build.AssertLine(line => line.Contains("error", StringComparison.Ordinal)
            && line.Contains("must not be the input folder, be inside it or contain it", StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(solution.ScriptsFolder, "out")));
    }
}
