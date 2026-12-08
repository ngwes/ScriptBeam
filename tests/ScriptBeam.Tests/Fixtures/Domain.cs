using Microsoft.Extensions.Caching.Distributed;

namespace ScriptBeam.Tests.Fixtures;

public class Order
{
    public decimal Total { get; set; }

    public string Currency { get; set; } = "EUR";
}

public class Customer
{
    public string Id { get; set; } = "";

    public string Country { get; set; } = "";
}

public class OrderContext
{
    public Order Order { get; init; } = new();

    public Customer Customer { get; init; } = new();

    public Func<string, decimal> RateFor { get; init; } = _ => 0m;

    public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);

    public Action<string> Log { get; init; } = _ => { };

    public Func<Task> Gate { get; init; } = () => Task.CompletedTask;

    public CancellationToken Cancellation { get; init; }
}

public class Box<T>
{
    public T Value { get; init; } = default!;
}

// A context with a member typed from an assembly outside the shared framework.
public class CacheHolderContext
{
    public IDistributedCache? Cache { get; init; }
}

// Not visible outside the test assembly.
internal class HiddenContext
{
}
