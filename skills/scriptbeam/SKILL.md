---
name: scriptbeam
description: Use when a .NET application must run C# code that it receives as text at run time (pricing rules, discounts, eligibility conditions, formulas kept in a database or in configuration) against its own objects, and you are about to add the ScriptBeam package, create a ScriptEngine or write the first call to RunAsync.
---

ScriptBeam (NuGet package `ScriptBeam`, namespace `ScriptBeam`, .NET 10) compiles C# script text, runs it against a context object you pass, and returns a result of the type you name. Every call loads the compiled script into its own collectible load context and unloads it when the script ends, so a long-running process can run any number of different scripts without its loaded code growing.

## When to use it

| Situation | Use ScriptBeam? |
|---|---|
| Rules or formulas that change without a deploy and are stored as text | Yes |
| Many different scripts over the life of one process | Yes: the code of each run is unloaded |
| Logic you know when you build the application | No: write it in C# |
| Text from people you do not trust | No: a script can use the whole .NET framework and do anything your process can. ScriptBeam is not a sandbox |
| An application published as a single file | No: ScriptBeam reads the framework and every referenced assembly from files on disk |

## Install

```bash
dotnet add package ScriptBeam
```

## Smallest working example

<!-- example: scriptbeam/quick-start -->
```csharp
using ScriptBeam;

var engine = new ScriptEngine();

string rule = "Order.Total >= 100m ? Order.Total * 0.05m : 0m"; // text from your database
var context = new DiscountContext { Order = new Order { Total = 250m } };

decimal discount = await engine.RunAsync<DiscountContext, decimal>(rule, context); // 12.50

public class DiscountContext
{
    public Order Order { get; init; } = new();
}

public class Order
{
    public decimal Total { get; init; }
}
```

The signature is `Task<TResult> RunAsync<TContext, TResult>(string code, TContext context, string? cacheKey = null, CancellationToken cancellationToken = default) where TContext : class`.

- The script reads the public members of the context by name: `Order`, not `context.Order`.
- `TContext` and `TResult` must be public types (`context-design` has the rule).
- A script that does not compile fails the returned task with `ScriptCompilationException`, whose `Errors` give line, column, compiler id and message.
- Whatever the script, or a delegate of the context, throws reaches you unchanged.
- Cancelling `cancellationToken` stops the wait, not the script; a script that has not started yet when the token is cancelled does not start (`memory-and-lifetime`).

## One engine for the application

Create one `ScriptEngine` when the application starts and use it everywhere: it is safe to call from many threads at once. The constructor reads the options; changing them afterwards has no effect on that engine. Give every call its own context object.

A call compiles on the thread that makes it, with or without a token (unless a cache read that did not complete at once came first), and holds that thread for the whole compilation. To run calls in parallel, or to keep a UI thread free, start each with `Task.Run`:

<!-- example: scriptbeam/shared-engine -->
```csharp
var engine = new ScriptEngine();
decimal[] totals = [50m, 250m, 1000m];

decimal[] discounts = await Task.WhenAll(totals.Select(total => Task.Run(() =>
    engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = new Order { Total = total } }))));
// [0m, 12.50m, 50m]
```

## Options

`ScriptEngineOptions`, passed to the constructor:

| Option | Default | Covered by |
|---|---|---|
| `References`: assemblies scripts may use beyond .NET and the context and result types | empty | `context-design` |
| `Imports`: namespaces every script gets | `System`, `System.Collections.Generic`, `System.Linq`, `System.Threading.Tasks` | `writing-scripts` |
| `Cache`, `CacheEntryOptions`, `OnCacheError`, `CacheTimeout`: storing compiled scripts in an `IDistributedCache` | no cache; one second | `caching` |
| `EmitDebugInformation`: script line numbers in stack traces | `false` | `troubleshooting` |

## Read next

| Skill | Load it when |
|---|---|
| `writing-scripts` | Writing, generating or reviewing script text |
| `context-design` | Designing the context class: data, delegates, references, cancellation |
| `caching` | Skipping compilation with a distributed cache, choosing cache keys |
| `memory-and-lifetime` | Keeping memory bounded, cancelling calls, deciding what a script may return |
| `troubleshooting` | An exception, a script change that does not take effect, memory that does not go down |
