using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

public class SetterTests
{
    private const string Context = """
        namespace Shop
        {
            public class CartContext
            {
                public const int MaxLines = 100;

                public static readonly string DefaultCurrency = "EUR";

                public decimal Budget;

                public readonly decimal Ceiling = 500m;

                public decimal Total { get; set; }

                public string Coupon { get; init; } = "";

                public int Lines { get; private set; }

                public int Attempts { get; protected set; }

                public int Visits { get; internal set; }

                public decimal Limit { set { } }

                public decimal Rate { get; }
            }
        }
        """;

    [Theory]
    [InlineData("Budget")]
    [InlineData("Total")]
    [InlineData("Limit")]
    public void A_publicly_settable_member_can_be_assigned(string member)
    {
        var run = Assign(member, "1");

        run.AssertCompilesCleanly();
    }

    [Theory]
    [InlineData("MaxLines", "1")]
    [InlineData("DefaultCurrency", "\"USD\"")]
    [InlineData("Ceiling", "1")]
    [InlineData("Coupon", "\"SPRING\"")]
    [InlineData("Lines", "1")]
    [InlineData("Attempts", "1")]
    [InlineData("Visits", "1")]
    [InlineData("Rate", "1")]
    public void A_member_that_cannot_be_publicly_set_cannot_be_assigned(string member, string value)
    {
        var run = Assign(member, value);

        Assert.Equal(["CS0200"], run.ErrorIds);
    }

    [Fact]
    public void Only_publicly_settable_members_get_a_setter()
    {
        var run = Assign("Total", "1");
        var source = run.Source("Cart.Context.g.cs");

        Assert.Contains("private static int MaxLines { get => throw null!; }", source);
        Assert.Contains("private static string DefaultCurrency { get => throw null!; }", source);
        Assert.Contains("private decimal Budget { get => throw null!; set { } }", source);
        Assert.Contains("private decimal Ceiling { get => throw null!; }", source);
        Assert.Contains("private decimal Total { get => throw null!; set { } }", source);
        Assert.Contains("private string Coupon { get => throw null!; }", source);
        Assert.Contains("private int Lines { get => throw null!; }", source);
        Assert.Contains("private int Attempts { get => throw null!; }", source);
        Assert.Contains("private int Visits { get => throw null!; }", source);
        Assert.Contains("private decimal Limit { set { } }", source);
        Assert.Contains("private decimal Rate { get => throw null!; }", source);
    }

    [Fact]
    public void A_member_without_a_public_getter_cannot_be_read()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Context, """
            using Shop;

            partial class Cart : Script<CartContext, decimal>
            {
                protected override decimal Run() => Limit;
            }
            """);

        Assert.Equal(["CS0154"], run.ErrorIds);
    }

    private static GeneratorRun Assign(string member, string value) =>
        GeneratorRun.For(Shop.EngineImports, Context, $$"""
            using Shop;

            partial class Cart : Script<CartContext, decimal>
            {
                protected override decimal Run()
                {
                    {{member}} = {{value}};
                    return 0m;
                }
            }
            """);
}
