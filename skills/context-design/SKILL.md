---
name: context-design
description: Use when designing or changing the context class that ScriptBeam scripts run against (the TContext of ScriptEngine.RunAsync), such as choosing its data and delegate members, lending scripts capabilities like lookups or logging, exposing a type from an assembly outside .NET (CS0012), making a context delegate run on a particular thread, or letting a script stop when the host cancels.
---

The context is an ordinary public class. Its public members are all a script can read by name, and its delegate members are the capabilities the host lends to scripts. ScriptBeam knows nothing about them: it compiles the script against the context type and passes your instance in.

## Data plus delegates

Expose data as properties and capabilities as `Func<…>` and `Action<…>` members. Build the instance for each call:

<!-- example: context-design/context-type -->
```csharp
var rates = new Dictionary<string, decimal> { ["IT"] = 0.10m };
var blocked = new HashSet<string> { "c-13" };
var log = new List<string>();
var context = new DiscountContext
{
    Order = new Order { Total = 2000m },
    Customer = new Customer { Id = "c-7", Country = "IT" },
    RateFor = country => rates.GetValueOrDefault(country),
    IsBlockedAsync = id => Task.FromResult(blocked.Contains(id)),
    Log = log.Add,
};

decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context); // 200

public class DiscountContext
{
    public Order Order { get; init; } = new();
    public Customer Customer { get; init; } = new();
    public Func<string, decimal> RateFor { get; init; } = _ => 0m;
    public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);
    public Action<string> Log { get; init; } = _ => { };
}
```

The script calls delegate members like methods, and awaits the ones that return a task:

<!-- script: context-design/discount-rule -->
```csharp
if (await IsBlockedAsync(Customer.Id))
{
    Log($"{Customer.Id} is blocked");
    return 0m;
}
return Order.Total * RateFor(Customer.Country);
```

- An exception thrown by a delegate reaches the caller of `RunAsync` unchanged: the same instance, not a wrapper.
- Lend narrow delegates (`RateFor`, `IsBlockedAsync`) rather than whole services (a database context, a service provider, an HTTP client). The script's contract stays small and testable with plain lambdas, and no service assembly has to be referenced.
- Give each call its own context. A context shared by concurrent calls has its delegates called concurrently.

## What scripts can see

- `TContext` must be a class. It and `TResult` must be public, as must their generic arguments; otherwise the call throws `ArgumentException` naming the type. A generic context such as `Box<Order>` works.
- Only public members are visible: properties, fields, methods and delegate members. An `internal` member fails to compile with `CS0103`, "The name '…' does not exist in the current context".

## References

Scripts compile against the shared .NET framework, the assemblies that define `TContext`, `TResult`, their generic arguments and array element types, and the engine's `References`. A script that uses a member whose type comes from any other assembly fails with `CS0012`, naming the assembly to add. Add it to `References`; an extension method also needs its namespace in `Imports`, or the call fails with `CS1061`:

<!-- example: context-design/references -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions
{
    References = { typeof(ILogger).Assembly },    // Microsoft.Extensions.Logging.Abstractions
    Imports = { "Microsoft.Extensions.Logging" }, // the LogInformation extension method
});

decimal total = await engine.RunAsync<AuditedContext, decimal>(
    "Logger.LogInformation(\"Order total {Total}\", Order.Total);\nreturn Order.Total;",
    new AuditedContext { Order = order, Logger = logger });

public class AuditedContext
{
    public Order Order { get; init; } = new();
    public ILogger Logger { get; init; } = NullLogger.Instance;
}
```

Every referenced assembly must be a file on disk; one that is not gives `NotSupportedException` (`troubleshooting` says where and why).

## Threads

Context delegates run on the thread the script is on at that moment:

- With a token that can be cancelled, the script starts on the thread pool, so a delegate that blocks cannot keep the caller from stopping the wait.
- With no token (or one that cannot be cancelled), it starts within the call itself: on the caller's thread when no cache key is given or when the cache answers at once. After a cache read or write that did not complete at once, the call continues on whichever thread completed it, usually a thread-pool thread, and the script starts there.
- In every case the script starts on the default task scheduler, never on the caller's `TaskScheduler`, and runs without the caller's synchronization context, so nothing it does is posted back to either; this matters when the caller runs inside a custom scheduler. After an `await` that does not complete at once it continues on the thread pool; after one whose task had already completed (a delegate returning `Task.FromResult`, say) it stays on the same thread.
- A context delegate that needs a particular thread, such as a UI thread, marshals there itself.

## Cancellation

Cancelling the token passed to `RunAsync` stops the wait, not the script; a script that has not started yet when the token is cancelled does not start. To really stop a script, put the same token in the context, and have the script and the delegates honour it:

<!-- example: context-design/cancellation -->
```csharp
using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var context = new BatchContext { Orders = orders, Cancellation = cancellation.Token };

decimal total = await engine.RunAsync<BatchContext, decimal>(script, context, cancellationToken: cancellation.Token);

public class BatchContext
{
    public IReadOnlyList<Order> Orders { get; init; } = [];
    public CancellationToken Cancellation { get; init; }
}
```

<!-- script: context-design/cancellable-script -->
```csharp
var total = 0m;
foreach (var order in Orders)
{
    Cancellation.ThrowIfCancellationRequested();
    total += order.Total;
}
return total;
```

A delegate the host builds can capture the same token in its lambda, so the script does not have to pass it along.

## Read next

- `writing-scripts`: what the script side can write.
- `memory-and-lifetime`: what happens to a script that ignores the token.
- `troubleshooting`: compile errors and exceptions by symptom.
