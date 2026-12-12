using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// What a script cannot use by name is not given to the script class either.
public class ExposureTests
{
    private const string Context = """
        namespace Shop
        {
            public class ShopContext
            {
                public ShopContext()
                {
                }

                public ShopContext(Order order)
                {
                    Order = order;
                }

                public Order Order { get; init; } = new();

                public event EventHandler? OrderChanged;

                public decimal this[string sku] => 0m;

                public static ShopContext operator +(ShopContext left, ShopContext right) => left;

                public static implicit operator Order(ShopContext context) => context.Order;

                public override string ToString() => "shop";

                internal decimal Margin { get; set; }

                protected decimal Markup { get; set; }

                private decimal Cost { get; set; }

                protected internal void Audit() => OrderChanged?.Invoke(this, EventArgs.Empty);

                private protected int Secret = 1;

                internal static int Counter = 1;
            }
        }
        """;

    [Fact]
    public void Only_public_properties_fields_and_methods_become_stubs()
    {
        var run = Use("Order.Total");

        run.AssertCompilesCleanly();
        var source = run.Source("Pricing.Context.g.cs");
        var stubs = source.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("private", StringComparison.Ordinal));
        Assert.Equal(["private global::Shop.Order Order { get => throw null!; }"], stubs);
    }

    [Theory]
    [InlineData("Margin")]
    [InlineData("Markup")]
    [InlineData("Cost")]
    [InlineData("Secret")]
    [InlineData("Counter")]
    public void A_member_that_is_not_public_cannot_be_used_by_name(string member)
    {
        var run = Use(member);

        Assert.Equal(["CS0103"], run.ErrorIds);
    }

    [Fact]
    public void An_event_cannot_be_used_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Context, """
            using Shop;

            partial class Pricing : Script<ShopContext, decimal>
            {
                protected override decimal Run()
                {
                    OrderChanged += (_, _) => { };
                    return 0m;
                }
            }
            """);

        Assert.Equal(["CS0103"], run.ErrorIds);
    }

    [Fact]
    public void A_method_that_is_not_public_cannot_be_called_by_name()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, Context, """
            using Shop;

            partial class Pricing : Script<ShopContext, decimal>
            {
                protected override decimal Run()
                {
                    Audit();
                    return 0m;
                }
            }
            """);

        Assert.Equal(["CS0103"], run.ErrorIds);
    }

    [Fact]
    public void Indexers_operators_and_constructors_are_not_given_to_the_script_class()
    {
        var run = Use("Order.Total");

        var source = run.Source("Pricing.Context.g.cs");
        Assert.DoesNotContain("this[", source);
        Assert.DoesNotContain("operator", source);
        Assert.DoesNotContain("ShopContext(", source);
        Assert.DoesNotContain("ToString", source);
    }

    private static GeneratorRun Use(string expression) =>
        GeneratorRun.For(Shop.EngineImports, Shop.Domain, Context, $$"""
            using Shop;

            partial class Pricing : Script<ShopContext, decimal>
            {
                protected override decimal Run() => {{expression}};
            }
            """);
}
