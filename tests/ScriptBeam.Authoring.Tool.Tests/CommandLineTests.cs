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

        AssertUsageError(result, $"The option '{option}' needs a value.");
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

        AssertUsageError(result, $"The value '{import}' of the option '--import' is not a namespace.");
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
