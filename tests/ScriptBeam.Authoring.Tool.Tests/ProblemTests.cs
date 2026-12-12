namespace ScriptBeam.Authoring.Tool.Tests;

public class ProblemTests
{
    [Fact]
    public void A_syntax_error_is_reported_with_the_compiler_id_and_stops_the_file()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => Order.Total *;

                private int rate;
            }
            """);

        var problem = Assert.Single(problems);
        Assert.Equal(new Problem("CS1525", "Invalid expression term ';'", 3, 54), problem);
    }

    [Fact]
    public void SBT001_a_file_without_a_script_class()
    {
        var problems = Problems("""
            using Shop;

            class Helper : List<int>
            {
            }
            """);

        Assert.Equal(
            [new Problem("SBT001", "No script class found: the file must declare one class deriving from Script<TContext, TResult> or AsyncScript<TContext, TResult>", 1, 1)],
            problems);
    }

    [Fact]
    public void SBT001_an_empty_file()
    {
        var problem = Assert.Single(Problems(""));

        Assert.Equal(("SBT001", 1, 1), (problem.Code, problem.Line, problem.Column));
    }

    [Fact]
    public void SBT002_every_extra_script_class()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }

            partial class Surcharge : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 1m;
            }

            partial class Rounding : AsyncScript<DiscountContext, decimal>
            {
                protected override Task<decimal> Run() => Task.FromResult(1m);
            }
            """);

        Assert.Equal(
            [
                new Problem("SBT002", "A file holds one script: move the class 'Surcharge' to a file of its own", 6, 15),
                new Problem("SBT002", "A file holds one script: move the class 'Rounding' to a file of its own", 11, 15),
            ],
            problems);
    }

    [Fact]
    public void SBT003_a_nested_script_class()
    {
        var problems = Problems("""
            class Scripts
            {
                partial class Discount : Script<DiscountContext, decimal>
                {
                    protected override decimal Run() => 0m;
                }
            }
            """);

        Assert.Equal(
            [new Problem("SBT003", "The script class 'Discount' must be a top-level, non-generic class", 3, 19)],
            problems);
    }

    [Fact]
    public void SBT003_a_generic_script_class()
    {
        var problems = Problems("""
            partial class Discount<T> : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;
            }
            """);

        Assert.Equal(
            [new Problem("SBT003", "The script class 'Discount' must be a top-level, non-generic class", 1, 15)],
            problems);
    }

    [Fact]
    public void SBT004_every_member_other_than_a_parameterless_Run()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                private const decimal Rate = 0.10m;

                protected override decimal Run() => Order.Total * Rate;

                private static decimal Round(decimal value) => value;

                public decimal Limit { get; set; }

                protected decimal Run(int extra) => extra;

                protected override decimal Run() => 1m;
            }
            """);

        const string message = "A script class holds only the Run method: other members have no equivalent in the generated script. " +
            "Put helper code inside Run, as a local function";
        Assert.Equal(
            [
                new Problem("SBT004", message, 3, 5),
                new Problem("SBT004", message, 7, 5),
                new Problem("SBT004", message, 9, 5),
                new Problem("SBT004", message, 11, 5),
                new Problem("SBT004", message, 13, 5),
            ],
            problems);
    }

    [Fact]
    public void SBT004_is_reported_where_the_member_starts_after_its_comments()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run() => 0m;

                /// <summary>The rate.</summary>
                [Obsolete]
                private decimal rate;
            }
            """);

        var problem = Assert.Single(problems);
        Assert.Equal(("SBT004", 6, 5), (problem.Code, problem.Line, problem.Column));
    }

    [Fact]
    public void SBT005_a_script_class_without_Run()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
            }
            """);

        Assert.Equal(
            [new Problem("SBT005", "The script class 'Discount' has no Run method with a body", 1, 15)],
            problems);
    }

    [Fact]
    public void SBT005_a_Run_without_a_body()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override partial decimal Run();
            }
            """);

        Assert.Equal(
            [new Problem("SBT005", "The script class 'Discount' has no Run method with a body", 1, 15)],
            problems);
    }

    [Fact]
    public void SBT005_and_SBT004_a_Run_with_parameters()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected decimal Run(decimal rate) => Order.Total * rate;
            }
            """);

        Assert.Equal(["SBT004", "SBT005"], problems.Select(problem => problem.Code));
    }

    [Fact]
    public void SBT006_every_this_and_base_inside_Run()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    var total = this.Order.Total;
                    decimal Twice() => this.Order.Total * 2;
                    return base.GetHashCode() + total + Twice();
                }
            }
            """);

        Assert.Equal(
            [
                new Problem("SBT006", "'this' has no meaning in a script: use the members of the context by name", 5, 21),
                new Problem("SBT006", "'this' has no meaning in a script: use the members of the context by name", 6, 28),
                new Problem("SBT006", "'base' has no meaning in a script: use the members of the context by name", 7, 16),
            ],
            problems);
    }

    [Fact]
    public void SBT009_every_conditional_compilation_directive()
    {
        var problems = Problems("""
            #define FEATURE
            #undef OTHER
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run()
                {
            #if FEATURE
                    return 1m;
            #elif OTHER
                    return 2m;
                    #else
                    return 0m;
            #endif
                }
            }
            """);

        Assert.Equal(
            [("SBT009", 1, 1), ("SBT009", 2, 1), ("SBT009", 9, 1), ("SBT009", 11, 1), ("SBT009", 13, 9), ("SBT009", 15, 1)],
            problems.Select(problem => (problem.Code, problem.Line, problem.Column)));
        Assert.Equal(
            "'#if' is not allowed: a script is compiled without the conditional compilation symbols of the project, " +
            "so the script could mean something other than the class",
            problems[2].Message);
    }

    [Fact]
    public void SBT009_a_symbol_of_the_project()
    {
        var problems = Problems("""
            partial class Discount : Script<DiscountContext, decimal>
            {
            #if DEBUG
                protected override decimal Run() => 1m;
            #endif
            }
            """);

        Assert.Equal([("SBT009", 3, 1), ("SBT009", 5, 1)], problems.Select(problem => (problem.Code, problem.Line, problem.Column)));
    }

    [Theory]
    [InlineData("namespace Shop.Scripts;\n\npartial class Discount : Script<DiscountContext, decimal>\n{\n    protected override decimal Run() => 0m;\n}\n", 3, 15)]
    [InlineData("namespace Shop.Scripts\n{\n    partial class Discount : Script<DiscountContext, decimal>\n    {\n        protected override decimal Run() => 0m;\n    }\n}\n", 3, 19)]
    public void SBT010_a_script_class_in_a_namespace(string source, int line, int column)
    {
        var problems = Problems(source);

        Assert.Equal(
            [new Problem("SBT010",
                "The script class 'Discount' is declared in a namespace: a script has no namespace, so a name could mean something else in it. " +
                "Declare the class outside any namespace",
                line,
                column)],
            problems);
    }

    [Fact]
    public void SBT012_an_AsyncScript_whose_Run_is_not_async()
    {
        var problems = Problems("""
            partial class CheckedDiscount : AsyncScript<DiscountContext, decimal>
            {
                protected override Task<decimal> Run() => Task.FromResult(Order.Total);
            }
            """);

        Assert.Equal(
            [new Problem("SBT012",
                "Run must be async in an AsyncScript: make Run async and await the task, because the body of a script returns the result, not a task",
                3,
                38)],
            problems);
    }

    [Fact]
    public void Problems_of_different_rules_are_all_reported()
    {
        var problems = Problems("""
            class Scripts
            {
                partial class Discount : Script<DiscountContext, decimal>
                {
                    private decimal rate;

                    protected override decimal Run() => this.rate;
                }
            }
            """);

        Assert.Equal(["SBT003", "SBT004", "SBT006"], problems.Select(problem => problem.Code));
    }

    private static IReadOnlyList<Problem> Problems(string source)
    {
        var (script, problems) = ScriptFile.Parse(source.ReplaceLineEndings("\n"), "discount.cs", "discount.cs");
        Assert.Null(script);
        return problems;
    }
}
