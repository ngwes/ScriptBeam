using ScriptBeam.Authoring.Package.Tests.Fixtures;

namespace ScriptBeam.Authoring.Package.Tests;

[Trait("Category", "Package")]
public class SettingsTests
{
    private const string Output = $"<ScriptBeamOutputFolder>{TestSolution.DefaultOutputSetting}</ScriptBeamOutputFolder>";

    [Fact]
    public void Without_an_output_folder_the_build_fails_and_names_the_property()
    {
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: "");
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build("-v:normal");

        build.AssertFailed();
        build.AssertLine(line => line.Contains("error", StringComparison.Ordinal) && line.Contains("ScriptBeamOutputFolder", StringComparison.Ordinal));
        Assert.DoesNotContain("ScriptBeam.Authoring.Tool.dll", build.Output);
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void With_generation_turned_off_the_project_builds_without_generating()
    {
        // No output folder either: it is required only when the scripts are generated.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: "<ScriptBeamGenerateScripts>false</ScriptBeamGenerateScripts>");
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.True(File.Exists(Path.Combine(solution.ScriptsBin, "Shop.Scripts.dll")));
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void A_design_time_build_does_not_run_the_tool()
    {
        using var solution = new TestSolution();
        solution.WriteScript("Discount.cs", ShopSources.Discount);
        // A design-time build does not build the projects it references.
        DotNet.Run(solution.Root, "build", Path.Combine(solution.Root, "Shop", "Shop.csproj"), "--disable-build-servers", "-nologo", "-tl:off").AssertExitCode(0);

        var designTime = solution.Build("-v:normal", "-p:DesignTimeBuild=true");

        designTime.AssertExitCode(0);
        Assert.DoesNotContain("ScriptBeam.Authoring.Tool.dll", designTime.Output);
        Assert.False(Directory.Exists(solution.OutputFolder));

        var build = solution.Build("-v:normal");

        build.AssertExitCode(0);
        Assert.Contains("ScriptBeam.Authoring.Tool.dll", build.Output);
        Assert.Equal(["Discount.csx"], TestSolution.Files(solution.OutputFolder));
    }

    [Fact]
    public void The_folder_of_the_script_classes_can_be_changed()
    {
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: Output + "<ScriptBeamScriptsFolder>Rules/Discounts</ScriptBeamScriptsFolder>");
        solution.Write("Shop.Scripts/Rules/Discounts/Discount.cs", ShopSources.Discount);
        // Outside the folder of the script classes: compiled with the project, never turned into a script.
        solution.WriteScript("Ignored.cs", """
            using Shop;

            partial class Ignored : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 1m;
            }
            """);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(["Discount.csx"], TestSolution.Files(solution.OutputFolder));
        Assert.Equal(ShopSources.DiscountScript, solution.ReadOutput("Discount.csx"));
    }

    [Fact]
    public void A_missing_folder_of_the_script_classes_fails_the_build_and_names_the_property()
    {
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: Output + "<ScriptBeamScriptsFolder>Rules</ScriptBeamScriptsFolder>");

        var build = solution.Build();

        build.AssertFailed();
        build.AssertLine(line => line.Contains("error", StringComparison.Ordinal) && line.Contains("ScriptBeamScriptsFolder", StringComparison.Ordinal));
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void An_output_folder_given_as_a_full_path_is_used_as_it_is()
    {
        using var solution = new TestSolution();
        var output = Path.Combine(solution.Root, "generated");
        solution.WriteScriptsProject(properties: $"<ScriptBeamOutputFolder>{output}</ScriptBeamOutputFolder>");
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(["Discount.csx"], TestSolution.Files(output));
    }

    [Fact]
    public void An_import_is_usable_in_the_class_and_in_the_script()
    {
        // Neither file has a using directive for Shop.Rules.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: Output, items: """<ScriptBeamImport Include="Shop.Rules" />""");
        solution.WriteScript("Threshold.cs", """
            using Shop;

            partial class Threshold : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total > Limits.VipThreshold ? 50m : 0m;
            }
            """);

        var build = solution.Build();

        build.AssertExitCode(0);
        var script = solution.ReadOutput("Threshold.csx");
        Assert.DoesNotContain("Shop.Rules", script);
        Assert.Equal(50m, ScriptRunner.Run(solution, "Threshold.csx", "VipOrder", "Shop.Rules"));
    }

    [Fact]
    public void An_assembly_the_script_needs_is_given_as_a_reference()
    {
        // Prices is a PriceList of Shop.Pricing: the engine compiles the script with the assembly of the context only,
        // so the script needs Shop.Pricing as a reference.
        using var solution = new TestSolution();
        solution.WriteScript("BookDiscount.cs", """
            using Shop;

            partial class BookDiscount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total * Prices.DiscountRate("book");
            }
            """);

        var without = solution.Build();

        without.AssertFailed();
        without.AssertLine(line => line.Contains("BookDiscount.cs(5,", StringComparison.Ordinal) && line.Contains("Shop.Pricing", StringComparison.Ordinal));
        Assert.False(Directory.Exists(solution.OutputFolder));

        solution.WriteScriptsProject(properties: Output, items: """<ScriptBeamReference Include="$(OutDir)Shop.Pricing.dll" />""");
        var with = solution.Build();

        with.AssertExitCode(0);
        Assert.Equal(["BookDiscount.csx"], TestSolution.Files(solution.OutputFolder));
    }

    [Fact]
    public void Without_default_imports_the_class_and_the_script_see_only_what_is_imported()
    {
        // The package adds no global using for the default namespaces of the engine, and the tool checks the script
        // without them: System.Linq, which the project imports for the class, does not reach the script.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: Output + "<ScriptBeamDefaultImports>false</ScriptBeamDefaultImports>");
        solution.WriteScript("Rounded.cs", """
            using Shop;

            partial class Rounded : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Math.Round(Order.Total / 7m, 2);
            }
            """);

        var withoutSystem = solution.Build();

        withoutSystem.AssertFailed();
        withoutSystem.AssertLine(line => line.Contains("Rounded.cs(5,", StringComparison.Ordinal) && line.Contains("CS0103", StringComparison.Ordinal));

        solution.WriteScript("Rounded.cs", """
            using System;
            using Shop;

            partial class Rounded : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Math.Round(Order.Lines.Sum(line => line.Price), 2);
            }
            """);
        solution.WriteScriptsProject(properties: Output + "<ScriptBeamDefaultImports>false</ScriptBeamDefaultImports>", items: """<Using Include="System.Linq" />""");

        var withoutLinqInTheScript = solution.Build();

        withoutLinqInTheScript.AssertFailed();
        var error = Assert.Single(withoutLinqInTheScript.Lines.Where(line => line.Contains(": error CS1061:", StringComparison.Ordinal)).Distinct());
        Assert.Contains(Path.Combine(solution.ScriptsFolder, "Rounded.cs") + "(6,", error);
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void A_project_with_several_target_frameworks_is_refused()
    {
        // Two names of .NET 10, so that both builds compile with what the SDK installs, without a download.
        using var solution = new TestSolution();
        solution.Write("Shop.Scripts/Shop.Scripts.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net10.0;netcoreapp10.0</TargetFrameworks>
                <ScriptBeamOutputFolder>{TestSolution.DefaultOutputSetting}</ScriptBeamOutputFolder>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="{PackageFeed.AuthoringId}" Version="{PackageFeed.Instance.Version}" PrivateAssets="all" />
                <ProjectReference Include="..\Shop\Shop.csproj" />
              </ItemGroup>
            </Project>
            """);
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build("-v:normal");

        build.AssertFailed();
        build.AssertLine(line => line.Contains("error", StringComparison.Ordinal) && line.Contains("single TargetFramework", StringComparison.Ordinal));
        Assert.DoesNotContain("ScriptBeam.Authoring.Tool.dll", build.Output);
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    [Fact]
    public void Dependencies_are_copied_beside_the_assembly_unless_the_project_says_otherwise()
    {
        using var solution = new TestSolution();

        Assert.Equal("true", Property(solution, "CopyLocalLockFileAssemblies"));

        solution.WriteScriptsProject(properties: Output + "<CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies>");

        Assert.Equal("false", Property(solution, "CopyLocalLockFileAssemblies"));
    }

    [Fact]
    public void The_settings_have_their_defaults()
    {
        using var solution = new TestSolution();

        Assert.Equal("Scripts", Property(solution, "ScriptBeamScriptsFolder"));
        Assert.Equal("true", Property(solution, "ScriptBeamGenerateScripts"));
        Assert.Equal("true", Property(solution, "ScriptBeamDefaultImports"));
    }

    [Fact]
    public void An_import_declared_after_the_package_reaches_the_class_and_the_script()
    {
        // Directory.Build.targets is imported after the build files of the packages.
        using var solution = new TestSolution();
        solution.Write("Directory.Build.targets", """
            <Project>
              <ItemGroup>
                <ScriptBeamImport Include="Shop.Rules" />
              </ItemGroup>
            </Project>
            """);
        solution.WriteScript("Threshold.cs", """
            using Shop;

            partial class Threshold : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total > Limits.VipThreshold ? 50m : 0m;
            }
            """);
        // The IDE takes the global usings from a design-time build, which does not build the projects it references.
        DotNet.Run(solution.Root, "build", Path.Combine(solution.Root, "Shop", "Shop.csproj"), "--disable-build-servers", "-nologo", "-tl:off").AssertExitCode(0);

        var designTime = solution.Build("-p:DesignTimeBuild=true");

        designTime.AssertExitCode(0);
        var usings = File.ReadAllText(Path.Combine(solution.ScriptsProjectFolder, "obj", "Debug", "net10.0", "Shop.Scripts.GlobalUsings.g.cs"));
        Assert.Contains("global using Shop.Rules;", usings);
        Assert.Contains("global using ScriptBeam.Authoring;", usings);
        Assert.Contains("global using System.Linq;", usings);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(50m, ScriptRunner.Run(solution, "Threshold.csx", "VipOrder", "Shop.Rules"));
    }

    [Fact]
    public void Folder_settings_written_on_lines_of_their_own_are_used_without_the_white_space()
    {
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: $"""
            <ScriptBeamOutputFolder>
                  {TestSolution.DefaultOutputSetting}
                </ScriptBeamOutputFolder>
                <ScriptBeamScriptsFolder>
                  Scripts
                </ScriptBeamScriptsFolder>
            """);
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(["Discount.csx"], TestSolution.Files(solution.OutputFolder));
    }

    [Fact]
    public void A_project_with_every_analysis_rule_as_an_error_builds()
    {
        // A script class is never instantiated and is not sealed, by design.
        using var solution = new TestSolution();
        solution.WriteScriptsProject(properties: Output + "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><AnalysisLevel>latest-all</AnalysisLevel>");
        solution.WriteScript("Discount.cs", ShopSources.Discount);

        var build = solution.Build();

        build.AssertExitCode(0);
        Assert.Equal(["Discount.csx"], TestSolution.Files(solution.OutputFolder));
    }

    [Fact]
    public void A_project_in_another_language_than_csharp_is_refused()
    {
        using var solution = new TestSolution();
        File.Delete(solution.ScriptsProject);
        var project = solution.Write("Shop.Scripts/Shop.Scripts.vbproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ScriptBeamOutputFolder>{TestSolution.DefaultOutputSetting}</ScriptBeamOutputFolder>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="{PackageFeed.AuthoringId}" Version="{PackageFeed.Instance.Version}" PrivateAssets="all" />
              </ItemGroup>
            </Project>
            """);
        solution.Write("Shop.Scripts/Rules.vb", """
            Public Module Rules
            End Module
            """);

        var build = DotNet.Run(solution.Root, "build", project, "--disable-build-servers", "-nologo", "-tl:off", "-v:normal");

        build.AssertFailed();
        build.AssertLine(line => line.Contains("error", StringComparison.Ordinal)
            && line.Contains("C# projects only", StringComparison.Ordinal)
            && line.Contains("VB", StringComparison.Ordinal));
        Assert.DoesNotContain("ScriptBeam.Authoring.Tool.dll", build.Output);
        Assert.False(Directory.Exists(solution.OutputFolder));
    }

    // The value of a property of the project of the scripts, once restored.
    private static string Property(TestSolution solution, string name)
    {
        DotNet.Run(solution.Root, "restore", solution.ScriptsProject, "-nologo", "-tl:off").AssertExitCode(0);
        var result = DotNet.Run(solution.Root, "msbuild", solution.ScriptsProject, "-nologo", "-getProperty:" + name);
        result.AssertExitCode(0);
        return result.Output.Trim();
    }
}
