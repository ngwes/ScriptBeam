using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class ReportTests
{
    private const string NotInAssembly =
        "is not in 'Shop.Scripts.dll' as a class deriving from Script<TContext, TResult> or AsyncScript<TContext, TResult>: " +
        "build the project of the scripts, then run the tool again";

    private const string Discount = """
        partial class Discount : Script<Shop.DiscountContext, decimal>
        {
            protected override decimal Run() => Order.Total * 0.10m;
        }
        """;

    [Fact]
    public void A_syntax_error_is_one_line_in_the_compiler_format()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total *;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{path}(3,54): error CS1525: Invalid expression term ';'",
                $"1 script(s): 1 failed. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.Equal("", result.Error);
    }

    [Fact]
    public void A_file_without_a_script_class_is_reported_at_its_start()
    {
        using var workspace = new Workspace().Build();
        var path = workspace.Write("helper.cs", "class Helper\n{\n}\n");

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            $"{path}(1,1): error SBT001: No script class found: the file must declare one class deriving from Script<TContext, TResult> or AsyncScript<TContext, TResult>",
            result.Lines[0]);
    }

    [Fact]
    public void Every_problem_of_a_file_is_reported()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                private const decimal Rate = 0.10m;

                protected override decimal Run() => this.Order.Total * Rate;
            }
            """);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(3, result.Lines.Length);
        Assert.StartsWith($"{path}(3,5): error SBT004: ", result.Lines[0], StringComparison.Ordinal);
        Assert.StartsWith($"{path}(5,41): error SBT006: ", result.Lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void SBT007_a_class_missing_from_the_assembly()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Surcharge"));
        var path = workspace.Write("discount.cs", Discount);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{path}(1,15): error SBT007: The script class 'Discount' {NotInAssembly}",
                $"1 script(s): 1 failed. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
    }

    [Fact]
    public void SBT007_a_class_of_the_assembly_that_is_not_a_script_class()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount", Base: null));
        var path = workspace.Write("discount.cs", Discount);

        var result = workspace.Run();

        Assert.Equal($"{path}(1,15): error SBT007: The script class 'Discount' {NotInAssembly}", result.Lines[0]);
    }

    [Fact]
    public void SBT007_a_class_in_another_namespace_of_the_assembly()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            namespace Shop.Scripts;

            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        var result = workspace.Run();

        Assert.Equal($"{path}(3,15): error SBT007: The script class 'Shop.Scripts.Discount' {NotInAssembly}", result.Lines[0]);
    }

    [Fact]
    public void SBT007_a_class_whose_types_cannot_be_loaded()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        File.Delete(Path.Combine(workspace.Bin, "Shop.dll"));
        var path = workspace.Write("discount.cs", Discount);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(
            $"{path}(1,15): error SBT007: The types of the script class 'Discount' could not be loaded from 'Shop.Scripts.dll': ",
            result.Lines[0],
            StringComparison.Ordinal);
        Assert.Contains("'Shop, Version=", result.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void The_problems_of_every_file_are_reported_in_the_order_of_the_files()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Surcharge"));
        var surcharge = workspace.Write("b/surcharge.cs", """
            partial class Surcharge : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Fee;
            }
            """);
        workspace.Write("a/discount.cs", Discount);
        var helper = workspace.Write("a/helper.cs", "class Helper\n{\n}\n");

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(3, result.Lines.Length);
        Assert.StartsWith($"{helper}(1,1): error SBT001: ", result.Lines[0], StringComparison.Ordinal);
        Assert.StartsWith($"{surcharge}(3,47): error CS1061: ", result.Lines[1], StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: b/surcharge.csx, line 2]", result.Lines[1], StringComparison.Ordinal);
        Assert.Equal($"3 script(s): 2 failed. Nothing was written to '{workspace.Output}'.", result.Lines[2]);
    }
}
