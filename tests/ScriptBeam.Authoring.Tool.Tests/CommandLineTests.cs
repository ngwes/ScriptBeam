using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class CommandLineTests
{
    private const string Discount = """
        partial class Discount : Script<Shop.DiscountContext, decimal>
        {
            protected override decimal Run() => 0m;
        }
        """;

    [Fact]
    public void No_arguments_is_a_usage_error()
    {
        var result = Workspace.RunWith();

        AssertUsageError(result, "--input, --output and --assembly are all required.");
    }

    [Theory]
    [InlineData("--input")]
    [InlineData("--output")]
    [InlineData("--assembly")]
    public void A_missing_required_option_is_a_usage_error(string missing)
    {
        using var workspace = new Workspace().Build();
        string[] args = ["--input", workspace.Input, "--output", workspace.Output, "--assembly", workspace.AssemblyPath];
        var index = Array.IndexOf(args, missing);

        var result = Workspace.RunWith([.. args[..index], .. args[(index + 2)..]]);

        AssertUsageError(result, "--input, --output and --assembly are all required.");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void An_unknown_argument_is_a_usage_error()
    {
        using var workspace = new Workspace().Build();

        var result = workspace.Run("--verbose");

        AssertUsageError(result, "Unexpected argument '--verbose'.");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Theory]
    [InlineData("--input")]
    [InlineData("--import")]
    [InlineData("--reference")]
    public void An_option_without_its_value_is_a_usage_error(string option)
    {
        using var workspace = new Workspace().Build();

        var result = workspace.Run(option);

        AssertUsageError(result, $"Missing value for the option '{option}'.");
    }

    [Theory]
    [InlineData("--input")]
    [InlineData("--output")]
    [InlineData("--import")]
    [InlineData("--reference")]
    public void An_option_followed_by_another_option_is_missing_its_value(string option)
    {
        using var workspace = new Workspace().Build();

        var result = Workspace.RunWith(option, "--assembly", workspace.AssemblyPath);

        AssertUsageError(result, $"Missing value for the option '{option}'.");
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    public void Help_writes_the_usage_to_standard_output(string help)
    {
        using var workspace = new Workspace().Build();

        var alone = Workspace.RunWith(help);
        var withOthers = workspace.Run(help);

        foreach (var result in new[] { alone, withOthers })
        {
            Assert.Equal(0, result.ExitCode);
            Assert.Equal("", result.Error);
            Assert.StartsWith("Usage: ScriptBeam.Authoring.Tool --input <folder>", result.Output, StringComparison.Ordinal);
            Assert.Contains("--no-default-imports", result.Output, StringComparison.Ordinal);
        }

        Assert.False(Directory.Exists(workspace.Output));
    }

    [Theory]
    [InlineData("System Text")]
    [InlineData("System.")]
    [InlineData(".System")]
    [InlineData("1Shop")]
    [InlineData("Shop.class")]
    [InlineData("global::System")]
    [InlineData("System.Collections.Generic.List<int>")]
    [InlineData(" System")]
    public void An_import_that_is_not_a_namespace_name_is_a_usage_error(string import)
    {
        using var workspace = new Workspace().Build();

        var result = workspace.Run("--import", import);

        AssertUsageError(result, $"The value '{import}' of the option '--import' is not a namespace name.");
    }

    [Fact]
    public void An_output_that_is_a_file_is_a_usage_error()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        File.WriteAllText(workspace.Output, "a file");

        var result = workspace.Run();

        AssertUsageError(result, $"The output folder '{workspace.Output}' is a file.");
        Assert.Equal("a file", File.ReadAllText(workspace.Output));
    }

    [Fact]
    public void The_output_folder_cannot_be_the_input_folder_be_inside_it_or_contain_it()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        var input = workspace.Input;
        var sameWritten = Path.Combine(workspace.Root, "out", "..", "Scripts") + Path.DirectorySeparatorChar;
        string[] outputs =
        [
            input,
            sameWritten,
            Path.Combine(input, "generated"),
            workspace.Root,
            .. OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? [input.ToUpperInvariant()] : Array.Empty<string>(),
        ];

        foreach (var output in outputs)
        {
            var result = Workspace.RunWith("--input", input, "--output", output, "--assembly", workspace.AssemblyPath);

            AssertUsageError(
                result,
                $"The output folder '{Path.TrimEndingDirectorySeparator(Path.GetFullPath(output))}' must not be the input folder, be inside it or contain it: " +
                "every .csx file under the output folder that the run does not generate is deleted.");
        }

        Assert.Equal(["discount.cs"], Directory.GetFiles(input, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public void An_output_folder_next_to_the_input_folder_with_a_similar_name_is_accepted()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);

        var result = Workspace.RunWith("--input", workspace.Input, "--output", workspace.Input + "-out", "--assembly", workspace.AssemblyPath);

        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void The_root_of_a_drive_or_file_system_is_not_an_output_folder()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var root = Path.GetPathRoot(workspace.Root)!;

        var result = Workspace.RunWith("--input", workspace.Input, "--output", root, "--assembly", workspace.AssemblyPath);

        AssertUsageError(
            result,
            $"The output folder '{root}' is the root of a drive or file system: the output folder must be a folder of its own, " +
            "because every .csx file under it that the run does not generate is deleted.");
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData(".git", false)]
    [InlineData("Shop.sln", false)]
    [InlineData("Shop.slnx", false)]
    [InlineData("Shop.App.csproj", false)]
    [InlineData("Shop.Pricing.fsproj", false)]
    [InlineData("build.proj", false)]
    public void A_folder_that_holds_a_repository_a_solution_or_a_project_is_not_an_output_folder(string entry, bool folder)
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        workspace.WriteOutput("old.csx", "return 1m;\n");
        var path = Path.Combine(workspace.Output, entry);
        if (folder)
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            File.WriteAllText(path, "");
        }

        var result = workspace.Run();

        AssertUsageError(
            result,
            $"The output folder '{workspace.Output}' holds '{entry}': the output folder must be a folder of its own, " +
            "because every .csx file under it that the run does not generate is deleted.");
        Assert.True(File.Exists(Path.Combine(workspace.Output, "old.csx")));
    }

    [Theory]
    [InlineData("Shop.App/Shop.App.csproj")]
    [InlineData("tools/build/Shop.slnx")]
    [InlineData("vendor/library/.git")]
    public void A_folder_with_a_repository_a_solution_or_a_project_anywhere_under_it_is_not_an_output_folder(string entry)
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        var build = workspace.WriteOutput("Shop.App/tools/build.csx", "return 1m;\n");
        workspace.WriteOutput(entry, "");

        var result = workspace.Run();

        AssertUsageError(
            result,
            $"The output folder '{workspace.Output}' holds '{entry}': the output folder must be a folder of its own, " +
            "because every .csx file under it that the run does not generate is deleted.");
        Assert.True(File.Exists(build));
    }

    [Fact]
    public void An_output_folder_that_is_a_link_to_the_input_folder_is_refused()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        var handWritten = Path.Combine(workspace.Input, "rounding.csx");
        File.WriteAllText(handWritten, "return 1m;\n");
        var links = Path.Combine(workspace.Root, "links");
        Links.LinkFolder(Path.Combine(links, "same"), workspace.Input);
        Links.LinkFolder(Path.Combine(links, "above"), workspace.Root);
        string[] outputs =
        [
            Path.Combine(links, "same"),
            Path.Combine(links, "same", "generated"),
            Path.Combine(links, "above", "Scripts"),
            Path.Combine(links, "above", "Scripts", "generated"),
        ];

        foreach (var output in outputs)
        {
            var result = Workspace.RunWith("--input", workspace.Input, "--output", output, "--assembly", workspace.AssemblyPath);

            AssertUsageError(
                result,
                $"The output folder '{output}' must not be the input folder, be inside it or contain it: " +
                "every .csx file under the output folder that the run does not generate is deleted.");
        }

        Assert.Equal(["discount.cs", "rounding.csx"], Directory.GetFiles(workspace.Input).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_input_folder_given_through_a_link_to_a_folder_inside_the_output_folder_is_refused()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var sources = Path.Combine(workspace.Output, "sources");
        Directory.CreateDirectory(sources);
        File.WriteAllText(Path.Combine(sources, "discount.cs"), Discount);
        var input = Path.Combine(workspace.Root, "links", "sources");
        Links.LinkFolder(input, sources);

        var result = Workspace.RunWith("--input", input, "--output", workspace.Output, "--assembly", workspace.AssemblyPath);

        AssertUsageError(
            result,
            $"The output folder '{workspace.Output}' must not be the input folder, be inside it or contain it: " +
            "every .csx file under the output folder that the run does not generate is deleted.");
    }

    [FactOnWindows]
    public void An_output_folder_written_with_the_long_path_prefix_is_compared_as_the_same_folder()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        var handWritten = Path.Combine(workspace.Input, "rounding.csx");
        File.WriteAllText(handWritten, "return 1m;\n");
        var output = @"\\?\" + workspace.Input;

        var result = Workspace.RunWith("--input", workspace.Input, "--output", output, "--assembly", workspace.AssemblyPath);

        AssertUsageError(
            result,
            $"The output folder '{output}' must not be the input folder, be inside it or contain it: " +
            "every .csx file under the output folder that the run does not generate is deleted.");
        Assert.True(File.Exists(handWritten));
    }

    [Fact]
    public void An_option_given_twice_is_a_usage_error()
    {
        using var workspace = new Workspace().Build();

        var result = workspace.Run("--output", workspace.Output);

        AssertUsageError(result, "The option '--output' is given more than once.");
    }

    [Fact]
    public void An_empty_path_is_a_usage_error()
    {
        using var workspace = new Workspace().Build();

        var result = Workspace.RunWith("--input", "", "--output", workspace.Output, "--assembly", workspace.AssemblyPath);

        AssertUsageError(result, "The value '' of the option '--input' is not a valid path.");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void An_empty_import_is_a_usage_error(string import)
    {
        using var workspace = new Workspace().Build();

        var result = workspace.Run("--import", import);

        AssertUsageError(result, $"The value '{import}' of the option '--import' is not a namespace name.");
    }

    [Fact]
    public void The_tool_runs_on_the_major_version_of_the_runtime_it_was_built_for()
    {
        var config = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ScriptBeam.Authoring.Tool.runtimeconfig.json"));

        Assert.Contains("\"rollForward\": \"Major\"", config, StringComparison.Ordinal);
        Assert.Contains("\"version\": \"10.0.", config, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_input_folder_is_a_usage_error()
    {
        using var workspace = new Workspace().Build();
        var missing = Path.Combine(workspace.Root, "nowhere");

        var result = Workspace.RunWith("--input", missing, "--output", workspace.Output, "--assembly", workspace.AssemblyPath);

        AssertUsageError(result, $"The input folder '{missing}' does not exist.");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void A_missing_assembly_is_a_usage_error()
    {
        using var workspace = new Workspace();
        workspace.Write("discount.cs", Discount);

        var result = workspace.Run();

        AssertUsageError(result, $"The assembly '{workspace.AssemblyPath}' does not exist: build the project of the scripts first.");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void A_file_that_is_not_an_assembly_is_a_usage_error()
    {
        using var workspace = new Workspace();
        workspace.Write("discount.cs", Discount);
        Directory.CreateDirectory(workspace.Bin);
        File.WriteAllText(workspace.AssemblyPath, "not an assembly");

        var result = workspace.Run();

        AssertUsageError(result, $"The assembly '{workspace.AssemblyPath}' could not be loaded: ");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void A_missing_reference_is_a_usage_error()
    {
        using var workspace = new Workspace().Build();
        workspace.Write("discount.cs", Discount);
        var missing = Path.Combine(workspace.Root, "lib", "Shop.Pricing.dll");

        var result = workspace.Run("--reference", missing);

        AssertUsageError(result, $"The reference '{missing}' does not exist.");
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void Relative_paths_are_taken_from_the_current_folder()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        workspace.Write("discount.cs", Discount);
        var current = Environment.CurrentDirectory;

        var result = Workspace.RunWith(
            "--input", Path.GetRelativePath(current, workspace.Input),
            "--output", Path.GetRelativePath(current, workspace.Output),
            "--assembly", Path.GetRelativePath(current, workspace.AssemblyPath));

        Assert.Equal(0, result.ExitCode);
        Assert.True(File.Exists(Path.Combine(workspace.Output, "discount.csx")));
    }

    private static void AssertUsageError(ToolResult result, string message)
    {
        Assert.Equal(2, result.ExitCode);
        Assert.Equal("", result.Output);
        Assert.StartsWith(message, result.Error, StringComparison.Ordinal);
        Assert.Contains(
            "Usage: ScriptBeam.Authoring.Tool --input <folder> --output <folder> --assembly <path> [--import <namespace>]... [--reference <path>]...",
            result.Error,
            StringComparison.Ordinal);
    }
}
