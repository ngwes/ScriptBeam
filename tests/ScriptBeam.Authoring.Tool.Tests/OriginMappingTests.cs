using ScriptBeam.Authoring.Tool.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tool.Tests;

public class OriginMappingTests
{
    [Fact]
    public void An_error_on_a_dedented_line_points_at_the_source()
    {
        var (path, line) = SingleError("""
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    var rate = 0.10m;

                    return Order.Price * rate;
                }
            }
            """);

        Assert.StartsWith($"{path}(9,22): error CS1061: ", line, StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: discount.csx, line 6]", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_on_the_first_line_of_an_expression_body_points_at_the_source()
    {
        var (path, line) = SingleError("""
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Price;
            }
            """);

        Assert.StartsWith($"{path}(3,47): error CS1061: ", line, StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: discount.csx, line 2]", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_on_the_first_line_of_an_expression_body_written_on_the_next_line_points_at_the_source()
    {
        var (path, line) = SingleError("""
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() =>
                    Order.Price;
            }
            """);

        Assert.StartsWith($"{path}(4,15): error CS1061: ", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_on_a_continuation_line_points_at_the_source()
    {
        var (path, line) = SingleError("""
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() =>
                    Order.Total > 1000m
                        ? Order.Price
                        : 0m;
            }
            """);

        Assert.StartsWith($"{path}(5,21): error CS1061: ", line, StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: discount.csx, line 3]", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_on_a_line_indented_with_tabs_points_at_the_source()
    {
        var (path, line) = SingleError(
            "partial class Discount : Script<Shop.DiscountContext, decimal>\n" +
            "{\n" +
            "\tprotected override decimal Run()\n" +
            "\t{\n" +
            "\t\treturn Order.Price;\n" +
            "\t}\n" +
            "}\n");

        Assert.StartsWith($"{path}(5,16): error CS1061: ", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_after_a_multi_line_string_points_at_the_source()
    {
        var (path, line) = SingleError(""""
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    var note = """
                        large order
                        """;
                    return Order.Price;
                }
            }
            """");

        Assert.StartsWith($"{path}(8,22): error CS1061: ", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_in_a_using_directive_points_at_its_name_in_the_source()
    {
        var (path, line) = SingleError("""
            using Shop;
              using   Shop.Promotions;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        Assert.StartsWith($"{path}(2,16): error CS0234: The type or namespace name 'Promotions' does not exist in the namespace 'Shop'", line, StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: discount.csx, line 3]", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_in_a_using_directive_written_over_several_lines_points_at_the_token_in_the_source()
    {
        var (path, line) = SingleError("""
            using Map = System.Collections.Generic.Dictionary<
                string,
                Shop.Internal.Hidden>;

            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        Assert.StartsWith($"{path}(3,10): error CS0234: The type or namespace name 'Internal' does not exist in the namespace 'Shop'", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_column_of_a_using_line_maps_into_its_directive()
    {
        var (script, _) = ScriptFile.Parse(
            "using Map = System.Collections.Generic.Dictionary<\n    string,\n    Shop.Internal.Hidden>;\n\n" +
            "partial class Discount : Script<DiscountContext, decimal> { protected override decimal Run() => 0m; }\n",
            "discount.cs",
            "discount.cs");
        const string generated = "using Map = System.Collections.Generic.Dictionary<string, Shop.Internal.Hidden>;";
        string[] source = ["using Map = System.Collections.Generic.Dictionary<", "    string,", "    Shop.Internal.Hidden>;"];
        Assert.Equal(generated, script!.Text.Split('\n')[1]);

        for (var column = 1; column <= generated.Length + 1; column++)
        {
            var (line, sourceColumn) = script.ToSource(2, column);
            Assert.InRange(line, 1, 3);
            Assert.InRange(sourceColumn, 1, source[line - 1].Length);
        }

        Assert.Equal((3, 10), script.ToSource(2, generated.IndexOf("Internal", StringComparison.Ordinal) + 1));
        Assert.Equal((2, 5), script.ToSource(2, generated.IndexOf("string", StringComparison.Ordinal) + 1));
        Assert.Equal((1, 7), script.ToSource(2, generated.IndexOf("Map", StringComparison.Ordinal) + 1));
    }

    [Fact]
    public void An_error_in_a_using_directive_written_over_two_lines_points_at_the_line_of_its_name()
    {
        var (path, line) = SingleError("""
            using
                Shop.Promotions;

            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        Assert.StartsWith($"{path}(2,10): error CS0234: ", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_without_a_position_in_the_script_is_reported_at_the_name_of_the_class()
    {
        using var workspace = new Workspace().Build(new ScriptClass("Discount"));
        var path = workspace.Write("discount.cs", """
            // The discount for large orders.
            partial class Discount : Script<Shop.DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        var result = workspace.Run("--import", "Shop.Promotions");

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith($"{path}(2,15): error CS0234: The type or namespace name 'Promotions' does not exist in the namespace 'Shop'", result.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith(" [the generated script does not compile: discount.csx, line 1]", result.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_that_does_not_come_from_the_source_maps_to_the_name_of_the_class()
    {
        var (script, _) = ScriptFile.Parse(
            "using Shop;\n\npartial class Discount : Script<DiscountContext, decimal>\n{\n    protected override decimal Run() => 0m;\n}\n",
            "discount.cs",
            "discount.cs");

        // Line 1 is the header, line 3 the empty line after the using directives, line 5 is past the end.
        Assert.Equal((3, 15), script!.ToSource(1, 4));
        Assert.Equal((3, 15), script.ToSource(3, 1));
        Assert.Equal((3, 15), script.ToSource(5, 1));
        Assert.Equal((3, 15), script.ToSource(0, 1));
        Assert.Equal((1, 1), script.ToSource(2, 1));
        Assert.Equal((5, 41), script.ToSource(4, 8));
    }

    [Fact]
    public void A_column_before_the_start_of_the_source_line_maps_to_the_first_column()
    {
        var (script, _) = ScriptFile.Parse(
            "partial class Discount : Script<DiscountContext, decimal> { protected override decimal Run() =>\nOrder.Total; }\n",
            "discount.cs",
            "discount.cs");

        // "return " comes before the expression, which starts the source line.
        Assert.Equal((2, 1), script!.ToSource(2, 1));
        Assert.Equal((2, 1), script.ToSource(2, 8));
    }

    private static (string Path, string Line) SingleError(string source, string className = "Discount")
    {
        using var workspace = new Workspace().Build(new ScriptClass(className));
        var path = workspace.Write("discount.cs", source.ReplaceLineEndings("\n"));

        var result = workspace.Run();

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(2, result.Lines.Length);
        return (path, result.Lines[0]);
    }
}
