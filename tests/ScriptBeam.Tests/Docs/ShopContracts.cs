// The context types of the README's script classes: the quick start's types with the delegates of "The context
// object", in the namespace Shop that the script classes import.
namespace Shop;

public class Order
{
    public string Id { get; init; } = "";

    public decimal Total { get; init; }
}

public class Customer
{
    public string Id { get; init; } = "";

    public string Country { get; init; } = "";
}

public class DiscountContext
{
    public Order Order { get; init; } = new();

    public Customer Customer { get; init; } = new();

    public Func<string, decimal> RateFor { get; init; } = _ => 0m;

    public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

    public Action<string> Log { get; init; } = _ => { };
}
