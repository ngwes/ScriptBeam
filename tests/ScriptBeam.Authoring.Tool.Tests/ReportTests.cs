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

    private const string GlobalHelpers = """

        public static class Helpers
        {
            public static decimal Rate => 0.10m;
        }

        """;

    [Fact]
    public void SBT013_a_type_outside_any_namespace_in_the_assembly_of_the_scripts()
    {
        using var workspace = new Workspace();
        var other = ShopAssemblies.Compile(Path.Combine(workspace.Root, "lib"), "Other", """
            namespace Other;

            public static class Helpers
            {
                public static decimal Rate => 0.50m;
            }
            """);
        workspace.Build(GlobalHelpers, [other], new ScriptClass("Discount"));
        workspace.Write("discount.cs", """
            using Other;

            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Helpers.Rate;
            }
            """);

        var result = workspace.Run("--reference", other);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{workspace.AssemblyPath}: error SBT013: {UnseenType("Helpers")}",
                $"1 script(s): 0 failed, and 1 problem with 'Shop.Scripts.dll'. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
        Assert.False(Directory.Exists(workspace.Output));
    }

    [Fact]
    public void SBT013_is_reported_once_for_each_type()
    {
        using var workspace = new Workspace().Build(
            GlobalHelpers + "internal enum Tier { Bronze, Gold }\n",
            [],
            new ScriptClass("Discount"),
            new ScriptClass("Winter"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));
        workspace.Write("winter.cs", RunTests.Source("Winter"));

        var result = workspace.Run();

        Assert.Equal(
            [
                $"{workspace.AssemblyPath}: error SBT013: {UnseenType("Helpers")}",
                $"{workspace.AssemblyPath}: error SBT013: {UnseenType("Tier")}",
                $"2 script(s): 0 failed, and 2 problems with 'Shop.Scripts.dll'. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
    }

    [Fact]
    public void SBT013_does_not_apply_when_the_assembly_of_the_scripts_is_a_reference()
    {
        using var workspace = new Workspace().Build(GlobalHelpers, [], new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount", "Order.Total * Helpers.Rate"));

        CompileCheckTests.AssertGenerated(workspace.Run("--reference", workspace.AssemblyPath));
    }

    [Fact]
    public void SBT013_does_not_apply_when_the_assembly_of_the_scripts_holds_a_context_type()
    {
        using var workspace = new Workspace().Build(
            GlobalHelpers + "namespace Shop.Scripts { public class LocalContext { public decimal Total { get; init; } } }\n",
            [],
            new ScriptClass("Discount", Context: "Shop.Scripts.LocalContext"));
        workspace.Write("discount.cs", """
            partial class Discount : Script<Shop.Scripts.LocalContext, decimal>
            {
                protected override decimal Run() => Total * Helpers.Rate;
            }
            """);

        CompileCheckTests.AssertGenerated(workspace.Run());
    }

    [Fact]
    public void SBT013_leaves_out_the_types_the_compiler_generates()
    {
        using var workspace = new Workspace().Build(
            "namespace Shop.Scripts { public static class Shapes { public static object Pair => new { Total = 1m, Reason = \"\" }; } }\n",
            [],
            new ScriptClass("Discount"));
        workspace.Write("discount.cs", RunTests.Source("Discount"));

        CompileCheckTests.AssertGenerated(workspace.Run());
    }

    private static string UnseenType(string name) =>
        $"'Shop.Scripts.dll' declares the type '{name}' outside any namespace, and it is not a script class: a script cannot see it, " +
        "so a name that means this type in a class could mean another type in the script. Move it to an assembly the engine references";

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
    public void SBT007_a_class_of_the_same_name_in_a_namespace_of_the_assembly()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Shop.Scripts.Discount"));
        var path = workspace.Write("discount.cs", Discount);

        var result = workspace.Run();

        Assert.Equal($"{path}(1,15): error SBT007: The script class 'Discount' {NotInAssembly}", result.Lines[0]);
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
            $"{path}(1,15): error SBT007: The types of the script class 'Discount' could not be loaded, because an assembly that " +
            "'Shop.Scripts.dll' depends on is missing: the dependencies of 'Shop.Scripts.dll' must be in the same folder as it (",
            result.Lines[0],
            StringComparison.Ordinal);
        Assert.Contains("'Shop, Version=", result.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SBT011_a_file_that_is_not_UTF8()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Note", Result: "string"));
        var path = Path.Combine(workspace.Input, "note.cs");

        // "Caf\xE9" is the Latin-1 encoding of a word with an accented letter: not valid UTF-8.
        byte[] head = [.. "partial class Note : Script<Shop.DiscountContext, string>\n{\n    protected override string Run() => \"Caf"u8];
        File.WriteAllBytes(path, [.. head, 0xE9, .. "\";\n}\n"u8]);

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(
            [
                $"{path}(3,44): error SBT011: The file is not valid UTF-8: save it as UTF-8",
                $"1 script(s): 1 failed. Nothing was written to '{workspace.Output}'.",
            ],
            result.Lines);
    }

    [Fact]
    public void A_file_with_a_byte_order_mark_is_UTF8()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        File.WriteAllBytes(Path.Combine(workspace.Input, "discount.cs"), [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(Discount)]);

        Assert.Equal(0, workspace.Run().ExitCode);
    }

    [Fact]
    public void A_source_that_cannot_be_read_is_one_error_line()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"), new ScriptClass("Surcharge"));
        workspace.Write("discount.cs", Discount);
        var locked = workspace.Write("surcharge.cs", Discount.Replace("Discount", "Surcharge", StringComparison.Ordinal));

        ToolResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = workspace.Run();
        }

        if (!OperatingSystem.IsWindows())
        {
            // Only Windows refuses to open a file that another handle holds without sharing.
            return;
        }

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(2, result.Lines.Length);
        Assert.StartsWith($"{locked}: error: The file could not be read: ", result.Lines[0], StringComparison.Ordinal);
        Assert.Equal($"2 script(s): 1 failed. Nothing was written to '{workspace.Output}'.", result.Lines[1]);
        Assert.Equal("", result.Error);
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
