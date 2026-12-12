namespace ScriptBeam.Authoring.Tests.Fixtures;

/// <summary>Sources of the example shop domain that the scripts of the tests run against.</summary>
internal static class Shop
{
    /// <summary>Orders, customers and the context of a discount script.</summary>
    public const string Domain = """
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;

        namespace Shop
        {
            public class Order
            {
                public static Order Empty { get; } = new();

                public string Id { get; init; } = "";

                public decimal Total { get; init; }

                public IReadOnlyList<OrderLine> Lines { get; init; } = [];
            }

            public class OrderLine
            {
                public string Sku { get; init; } = "";

                public int Quantity { get; init; }

                public decimal Price { get; init; }
            }

            public class Customer
            {
                public string Id { get; init; } = "";

                public string Country { get; init; } = "";

                public bool IsVip { get; init; }
            }

            public class DiscountContext
            {
                public Order Order { get; init; } = new();

                public Customer Customer { get; init; } = new();

                public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

                public Func<string, decimal> RateFor { get; init; } = _ => 0m;

                public Action<string> Log { get; init; } = _ => { };

                public CancellationToken Cancellation { get; init; }
            }
        }
        """;

    /// <summary>
    /// The namespaces the engine imports into every script by default, and the namespace of the base classes, as global
    /// usings of a project of script classes.
    /// </summary>
    public const string EngineImports = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading.Tasks;
        global using ScriptBeam.Authoring;
        """;
}
