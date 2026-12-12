using ScriptBeam.Authoring.Tests.Fixtures;

namespace ScriptBeam.Authoring.Tests;

// A context member named like its type (Order Order) is the member where a value is expected, and the name still
// means the type where a type is expected, as in a script.
public class SameNameTests
{
    [Fact]
    public void A_member_named_like_its_type_is_the_member_and_the_name_is_still_the_type()
    {
        var run = GeneratorRun.For(Shop.EngineImports, Shop.Domain, """
            using Shop;

            partial class Discount : Script<DiscountContext, decimal>
            {
                protected override decimal Run()
                {
                    Order current = Order;
                    var copy = new Order { Id = Order.Id, Total = Order.Total };
                    var empty = Order.Empty;
                    var lines = new List<Order> { current, copy, empty };
                    var name = typeof(Order).Name;
                    Order? none = default(Order);
                    return current.Total + lines.Sum(order => order.Total) + name.Length + (none?.Total ?? 0m);
                }
            }
            """);

        run.AssertCompilesCleanly();
    }

    [Fact]
    public void A_member_named_like_an_imported_type_wins_over_the_type_where_a_value_is_expected()
    {
        // System.Math is imported by the engine; the context member Math wins over it.
        var run = GeneratorRun.For(Shop.EngineImports, """
            namespace Shop
            {
                public class TaxContext
                {
                    public decimal Math { get; init; } = 0.2m;
                }
            }
            """, """
            using Shop;

            partial class Tax : Script<TaxContext, decimal>
            {
                protected override decimal Run() => Math * 2m;
            }
            """);

        run.AssertCompilesCleanly();
    }
}
