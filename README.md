# ScriptBeam

ScriptBeam runs C# script text against a context object and returns a result of the type you choose. The compiled code of every script can always be unloaded: once the script has ended and nothing still uses its code, such as work the script left running, the code is freed, so memory stays bounded however many scripts run, and however often.

Use it when an application has to run small pieces of logic that are stored as text and change without a redeploy: discount rules, validations, routing decisions. You write the script in plain C#, give it an object with the data and the operations it may use, and get back a typed result. Every call loads the compiled script into its own collectible load context and unloads it when the script ends; with a distributed cache, the compiled code is shared between calls and between processes, so a script is not compiled on every call.

<!-- docs-site:skip-start -->
Documentation site: <https://ngwes.github.io/ScriptBeam/>

Contents: [How it works](#how-it-works) · [Install](#install) · [Quick start](#quick-start) · [Writing scripts](#writing-scripts) · [The context object](#the-context-object) · [Caching](#caching) · [Memory and lifetime](#memory-and-lifetime) · [Errors](#errors) · [Cancellation](#cancellation) · [Debug information](#debug-information) · [References and imports](#references-and-imports) · [Security](#security) · [Limitations](#limitations) · [Agent skills](#agent-skills) · [License](#license)
<!-- docs-site:skip-end -->

## How it works

Every call to `ScriptEngine.RunAsync` goes through the same steps:

1. **Compile.** The text is compiled as a C# script with the Roslyn compiler, against the type of your context object and the result type you ask for. With a cache key, the compiled code is read from the cache instead, when it is there.
2. **Load.** The compiled assembly is loaded into a new collectible `AssemblyLoadContext`, used by this call only.
3. **Run.** The script runs with your context object; it sees the context's public members by name.
4. **Unload.** When the script's task completes, whatever the outcome, the load context is unloaded. The garbage collector then frees the code.

The engine keeps nothing of a script between calls: no loaded code, no reference to your context or to the result. That is what lets it promise that the code can always be released. The price is that every call loads the script again; [Caching](#caching) and [Memory and lifetime](#memory-and-lifetime) give measured costs.

Create one `ScriptEngine` and keep it for the life of the application. It is safe to use from many threads. Its options are read when it is constructed; changing them afterwards has no effect on it.

## Install

ScriptBeam targets .NET 10. It will be available on NuGet as the package `ScriptBeam`; once published, add it with:

```shell
dotnet add package ScriptBeam
```

It depends on `Microsoft.CodeAnalysis.CSharp` (the C# compiler) and `Microsoft.Extensions.Caching.Abstractions` (for `IDistributedCache`). It does not depend on any particular cache backend.

## Quick start

A script is C# text, typically stored outside the application. This one gives a 10% discount on orders above 1000:

<!-- script: quick-start-script -->
```csharp
Order.Total > 1000m ? Order.Total * 0.10m : 0m
```

The host gives it a context object and asks for a `decimal`:

<!-- example: quick-start -->
```csharp
using ScriptBeam;

// One engine for the whole application.
var engine = new ScriptEngine();

string script = await File.ReadAllTextAsync("rules/discount.csx");

var context = new DiscountContext
{
    Order = new Order { Id = "o-1", Total = 1200m },
    Customer = new Customer { Id = "c-42", Country = "IT" },
};

decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context);
// discount is 120.00; for an order of 800 it would be 0

// The script sees the public members of the context by name: Order, Customer.
public class DiscountContext
{
    public Order Order { get; init; } = new();
    public Customer Customer { get; init; } = new();
}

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
```

The first type argument of `RunAsync` is the context type, the second the result type. The engine needs no options here: the assemblies that declare the context and result types are referenced automatically, and `Order` and `Customer` are declared in the same assembly as the context. When they are not, see [References and imports](#references-and-imports).

The other sections reuse this script, these types and this context. The context class gains members along the way: the delegates `RateFor`, `IsBlockedAsync` and `Log` in [The context object](#the-context-object), and the token `Cancellation` in [Cancellation](#cancellation). Each example that uses one of them says so.

## Writing scripts

A script is a single expression, whose value is the result, or a sequence of statements. In a sequence, `return` ends the script with its value. A script may use `await` anywhere:

<!-- script: script-statements -->
```csharp
if (Order.Total < 100m)
    return 0m;

if (await IsBlockedAsync(Customer.Id))
    return 0m;

decimal RateIn(string country) => country switch
{
    "IT" => 0.10m,
    "FR" => 0.08m,
    _ => 0.05m,
};

return Math.Round(Order.Total * RateIn(Customer.Country), 2);
```

For an order of 1200 from Italy by a customer who is not blocked, it returns 120.00. `IsBlockedAsync` is a delegate that the host adds to the context; [The context object](#the-context-object) shows how.

A sequence of statements can also end with an expression without a semicolon instead of a `return`; the value of that expression is the result:

<!-- script: script-final-expression -->
```csharp
var rate = Customer.Country == "IT" ? 0.10m : 0.05m;
Order.Total * rate
```

For the quick start's order of 1200 from Italy, it returns 120.00.

The rules:

- **Context members by name.** The script reads `Order`, not `context.Order`. It sees the public members of the context only.
- **The result** is converted to the result type with the usual C# implicit conversions: `1` is fine for a `decimal`, `"text"` for an `int` is the compile error `CS0029`. `return null;` is allowed when the result type accepts null.
- **No result.** A script that reaches its end without a `return`, and whose last statement is not an expression, returns `default` of the result type: `0`, `false`, `null`.
- **`await`** works at the top level of the script. The call completes when the script's task does.
- **Declarations.** A script may declare local functions, as above, and classes of its own. Returning an instance of a class the script declares keeps the script's code loaded; see [Memory and lifetime](#memory-and-lifetime).
- **Namespaces.** `System`, `System.Collections.Generic`, `System.Linq` and `System.Threading.Tasks` are imported. A script can add its own `using` lines at the top, and the host can change the list for every script; see [References and imports](#references-and-imports).
- **Not supported:** `#r` (error `CS7099`) and `#load` (error `CS8099`). A script reaches other assemblies only through the host's references.
- **One script per call.** Nothing carries over from one call to the next: every call loads the code afresh, so whatever the script declares starts from scratch.

### Results of your own types

The result can be any type visible outside its assembly, including your own. The assembly of the result type is referenced automatically. To name the type, the script needs its namespace imported. With `public record DiscountDecision(decimal Amount, string Reason);` declared in the namespace `Shop.Pricing`:

<!-- example: result-types -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions
{
    Imports = { "Shop.Pricing" }, // so that the script can name DiscountDecision
});

DiscountDecision decision = await engine.RunAsync<DiscountContext, DiscountDecision>(
    """
    if (Order.Total > 1000m)
        return new DiscountDecision(Order.Total * 0.10m, "large order");
    return new DiscountDecision(0m, "none");
    """,
    context);
// decision is DiscountDecision { Amount = 120.00, Reason = large order }
```

A result type that is not visible outside its assembly (an `internal` class, a public class nested in an internal one, or a generic type with such a type argument) is rejected with an `ArgumentException` that names it.

## The context object

The context is an ordinary object of a class you write. Its data is what the script reads; its delegates are what the script can do. A delegate member (`Func`, `Action` or a delegate type of your own) is called from the script like a method, and awaited when it returns a task. This is how the host hands capabilities to scripts (a lookup, a database query, a log) without ScriptBeam knowing about them.

Here the quick start's `DiscountContext` gains three delegates, `RateFor`, `IsBlockedAsync` and `Log`:

<!-- example: context-delegates -->
```csharp
var context = new DiscountContext
{
    Order = new Order { Id = "o-1", Total = 1200m },
    Customer = new Customer { Id = "c-42", Country = "IT" },
    RateFor = country => rates.GetValueOrDefault(country),          // synchronous
    IsBlockedAsync = id => blocklist.ContainsAsync(id),             // asynchronous
    Log = message => logger.LogInformation("{Message}", message),
};

decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context);
// 120.00 with a rate of 0.10 for "IT"; 0 if the customer is blocked

public class DiscountContext
{
    public Order Order { get; init; } = new();
    public Customer Customer { get; init; } = new();

    // Capabilities: the script calls them like methods.
    public Func<string, decimal> RateFor { get; init; } = _ => 0m;
    public Func<string, Task<bool>> IsBlockedAsync { get; init; } = _ => Task.FromResult(false);
    public Action<string> Log { get; init; } = _ => { };
}
```

The script:

<!-- script: context-delegates-script -->
```csharp
Log($"Discount for order {Order.Id}");

if (await IsBlockedAsync(Customer.Id))
    return 0m;

return Order.Total * RateFor(Customer.Country);
```

The rules:

- **Visibility.** The context type must be a class visible outside its assembly: public, and, if nested, nested only in public types. Otherwise the call throws an `ArgumentException` that names the type. Generic context types work too, such as `Box<Order>` with a public `Box<T>`.
- **Public members only.** Properties, fields, methods and delegates are all usable, as long as they are public.
- **Exceptions.** An exception thrown by a delegate reaches the caller unchanged, as the same object, just like one thrown by the script itself.
- **Threads.** A delegate runs on whatever thread the script is running on, which may be a thread-pool thread. A delegate that must run on a particular thread, such as a UI thread, has to marshal there itself; see [Cancellation](#cancellation) for where scripts run.
- **References.** If a member of the context uses a type from an assembly outside the .NET framework, that assembly must be in `References`; see [References and imports](#references-and-imports).
- **Not a boundary.** The context decides what is convenient for a script, not what is possible: a script can do anything C# can. See [Security](#security).

The engine keeps no reference to the context after the call. The same context object can be passed to many calls, even concurrent ones, if its members are safe to share.

## Caching

Compiling is the expensive part of a call. Give the engine an `IDistributedCache` and pass a cache key, and the compiled code is stored under that key: later calls with the key, in this process or in any other process that shares the cache, run the stored code without compiling. The examples of this section use the quick start's script and context.

<!-- example: caching -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions
{
    Cache = cache, // any IDistributedCache: Redis, SQL Server, in-memory
});

// The first call compiles the script and stores the compiled code under the key.
decimal first = await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");

// Every later call with the key reads the compiled code and runs it: no compilation.
decimal second = await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");
```

Without a cache key the cache is not touched. Passing a key to an engine that has no cache throws an `InvalidOperationException`; an empty key throws an `ArgumentException`.

Measured on one machine (.NET 10.0.12, Windows, a two-line script, averages after a warm-up): a call that compiles and runs a new script took about 66 ms, and a call that reads the compiled code from an in-process cache, loads it, runs it and unloads it took about 6.4 ms. A remote cache adds its own round trip. Measure with your own scripts; these figures describe that machine, not a promise.

### The key is yours, and it must change when the script does

When an entry exists for the key, **the script text is neither compiled nor compared**: the stored code runs. The library does not compute, hash or alter the key. Put a version in it, and change the version whenever the script changes:

<!-- example: cache-version-in-key -->
```csharp
await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.10m", context, cacheKey: "discount:v1"); // 120.00

// Same key, new text: the text is ignored and the code stored for v1 runs.
await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.20m", context, cacheKey: "discount:v1"); // 120.00

// New key: the new text is compiled and stored under it.
await engine.RunAsync<DiscountContext, decimal>("Order.Total * 0.20m", context, cacheKey: "discount:v2"); // 240.00
```

A version number kept next to the script works, and so does a hash of the text, such as `"discount:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)))`.

The key should also change when **your own types** change. An entry records the context and result types by full name and assembly name, without the assembly version, so that a new build of your application can still use the entries of the previous one. The flip side is that an entry compiled against another version of your assemblies is not detected as such. What happens then depends on when .NET notices the difference:

- If the current types are compatible with the stored code, the entry works.
- If loading the stored code or locating its entry point fails (a `FileLoadException` or a `TypeLoadException` at that stage), the entry counts as unreadable: the call continues as if there had been no entry. The text passed to this call is compiled, written under the key and run; it can still fail to compile, and the script can still throw. This is not a cache failure, so `OnCacheError` is not called.
- If the difference shows only while the script runs, for example a `MissingMethodException` because a member the script uses has gone, that exception reaches the caller unchanged and the entry stays in the cache.

The typical case is a rolling deployment or a rollback with keys that carry no version: put a version of your context contract in the key, for example `"discount:v1:context-3"`.

### Other types under the same key

An entry compiled for other context or result types than the call asks for gives a `ScriptCacheMismatchException`. The script is not recompiled and the entry is not replaced:

<!-- example: cache-mismatch -->
```csharp
await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");

try
{
    // The code stored under the key returns a decimal, not a string.
    await engine.RunAsync<DiscountContext, string>("Customer.Country", context, cacheKey: "discount:v1");
}
catch (ScriptCacheMismatchException ex)
{
    Console.WriteLine(ex.CacheKey); // discount:v1
}
```

The message names the stored and the requested types. Use keys that identify the types, or remove the entry.

### When the cache fails

A cache backend that throws, or that does not answer within `CacheTimeout`, does not fail the call: the script is compiled and run as if there were no entry, and the exception is passed to `OnCacheError`.

<!-- example: cache-fallback -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions
{
    Cache = cache,                                   // its server is down
    CacheTimeout = TimeSpan.FromMilliseconds(500),   // a read or write that takes longer counts as failed
    OnCacheError = error => logger.LogWarning(error, "Script cache unavailable"),
});

// The read fails and is reported; the script is compiled and the call returns 120.00 all the same.
decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context, cacheKey: "discount:v1");
```

The details:

- `CacheTimeout` is one second by default. `Timeout.InfiniteTimeSpan` waits without limit. Any other value must be greater than zero and at most 4,294,967,294 milliseconds (about 49.7 days); the `ScriptEngine` constructor throws `ArgumentOutOfRangeException` for a value outside that range, with or without a cache. A timed-out operation is reported as a `TimeoutException`; it is left to finish in the background and its outcome is ignored.
- **What a dead cache costs.** While the backend does not answer, every call with a key waits up to `CacheTimeout` on the read before it compiles, so up to one second per call with the default, on top of the compilation. A backend whose client reports the failure at once costs only the compilation. Many clients do not: with `RedisCache`, a Redis server that could not be reached cost the full `CacheTimeout` on every call with a key (measured on one machine, Windows, with three settings of the Redis client), because the client waits for a connection instead of failing the command. Plan for that cost: a shorter `CacheTimeout`, or no cache key while the cache is known to be down. If the read answers but the write hangs, the call waits up to `CacheTimeout` again on the write. Choose the timeout from that: long enough for the slowest answers of a healthy cache, short enough to be paid on every call while the cache is down.
- Without `OnCacheError`, failures are dropped silently, so a dead cache goes unnoticed: set it. An exception thrown by `OnCacheError` itself is ignored.
- After a failed read, the call does not try to write.
- Cancelling the caller's token is not a cache failure: the call throws `OperationCanceledException`.
- An entry that cannot be read (unknown format, damaged bytes, code that does not load) counts as missing: the script is compiled and the entry overwritten.
- Two calls that miss the same key at the same time both compile and both write; the last write wins.
- `CacheEntryOptions` is passed to every write, for example to set an expiry. The engine copies it when it is constructed.
- An entry holds the compiled assembly, and its debug information when there is some; [Debug information and the cache](#debug-information-and-the-cache) explains how that combines with each engine's setting.

### Wiring a distributed cache

ScriptBeam contains no code specific to a cache product. With Redis, the package `Microsoft.Extensions.Caching.StackExchangeRedis` provides the `IDistributedCache`. Host configuration in an ASP.NET Core application, shown as an illustration (it is not run by the tests):

<!-- example: none -->
```csharp
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration.GetConnectionString("Redis");
    options.InstanceName = "scripts:"; // a prefix that the Redis cache adds to every key
});

builder.Services.AddSingleton(services =>
{
    var logger = services.GetRequiredService<ILogger<ScriptEngine>>();
    return new ScriptEngine(new ScriptEngineOptions
    {
        Cache = services.GetRequiredService<IDistributedCache>(),
        CacheEntryOptions = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromDays(30) },
        OnCacheError = error => logger.LogWarning(error, "Script cache unavailable"),
    });
});
```

Whoever can write to the cache can run code in your process; see [Security](#security).

## Memory and lifetime

ScriptBeam guarantees two things:

- After every execution, the script's code can be unloaded. Its load context is unloaded as soon as the script ends, and the garbage collector frees the code once nothing references it any more, which can take more than one collection.
- The number of assemblies and of load contexts in the process does not grow with the number of executions or of distinct scripts.

The test suite checks this by counting the script assemblies still loaded after forced garbage collections. You get the guarantee as long as nothing keeps a script's code alive. Things to know:

- **Unloading waits for the garbage collector.** It is not immediate: unloaded code stays in memory until the collector gets to it, which it does on its own schedule. Measured on one machine (.NET 10.0.12, Windows, two-line scripts, no forced collection during the run): over 1200 calls, each compiling and running a new script, at most 23 script assemblies were waiting to be collected in samples taken every 25 calls, and the process's private memory went from 85 MB to a peak of 116 MB; after a forced collection no script assembly was left and private memory was 106 MB. In a second run, of 1400 new scripts in four rounds with a forced collection after each, private memory after each round stayed between 101 and 110 MB. These figures describe that machine, not a promise.
- **A result that holds script code keeps it loaded.** If the returned value holds something defined inside the script, such as a lambda or an instance of a class the script declares, the code stays loaded for as long as you hold that value. Return data: numbers, strings, your own types.
- **A held exception keeps script code loaded.** An exception thrown by a script references the script's code through its stack trace. Keeping the exception object keeps that script loaded until it is dropped: a faulted task you store, a list of recent errors, or a logger that buffers the objects it receives and formats them later. Log the text of the exception (`ex.ToString()`), not the object.
- **Background work keeps script code loaded.** A script that starts work it does not await (a task, a timer) or subscribes to a static event keeps its own code loaded for as long as that work or subscription lives. ScriptBeam does not track or stop it.
- **A cancelled call does not unload a running script.** Cancelling stops the wait, not the script; its code stays loaded until it ends. See [Cancellation](#cancellation).
- **The first compilation has a fixed cost.** It loads the compiler and reads the metadata of the .NET framework assemblies, which are kept for the life of the process. On the machine above, in a process that did nothing else, the first call added about 84 MB of private memory (from 8 to 92 MB), and the second call about 1.5 MB more; this cost is paid once, not for each script or execution. The metadata of each assembly in `References` and of the assemblies of your context and result types is also read once and kept.
- **The compiler's tables grow up to a fixed ceiling.** The C# compiler keeps four static tables in its parser, each fixed at 65,536 slots: a cache of syntax nodes, shared tables of tokens and of trivia, and a string table. Each compilation fills a few slots, so the managed heap grows by a few hundred bytes per compilation (about 320 bytes for a text not seen before, about 90 to 100 bytes for the same text compiled again) until the tables are full; from then on, entries are overwritten, never added, and the heap stays flat. The ceiling depends on how large the scripts are, not on how many are compiled: with small scripts it is a few megabytes. In a deliberately extreme measurement, with scripts of 200 distinct literals each, the heap rose by about 13 MB and then stayed within ±0.02 MB over 1,600 more scripts. Running a cached script compiles nothing and adds nothing.

## Errors

When a script does not compile, the call throws a `ScriptCompilationException`. Its `Errors` list every compile error with its position in the script text (line and column start at 1), the compiler's identifier and its message; warnings are ignored. An error that has no position in the text, such as a namespace in `Imports` that does not exist, is reported at line 1, column 1.

<!-- example: compile-error -->
```csharp
try
{
    await engine.RunAsync<DiscountContext, decimal>("var rate = 0.10m;\nreturn Order.Totl * rate;", context);
}
catch (ScriptCompilationException ex)
{
    foreach (var error in ex.Errors)
    {
        Console.WriteLine($"{error.Id} at line {error.Line}, column {error.Column}: {error.Message}");
    }
    // CS1061 at line 2, column 14: 'Order' does not contain a definition for 'Totl' ...
}
```

The exception's message repeats the first error: `The script has 1 compile error(s). First: CS1061 at line 2, column 14: ...`.

Every exception the library can produce, and how it reaches you:

| Exception | Cause | Arrives |
|---|---|---|
| `ArgumentNullException` | `code` or `context` is null | thrown by the call to `RunAsync` |
| `ArgumentException` | `code` is empty or white space, `cacheKey` is empty, or the context or result type is not visible outside its assembly | thrown by the call to `RunAsync` |
| `InvalidOperationException` | a `cacheKey` is given and the engine has no cache | thrown by the call to `RunAsync` |
| `NotSupportedException` | an assembly in `References` has no file on disk, or the .NET framework assemblies have none (single-file publish) | thrown by the `ScriptEngine` constructor |
| `NotSupportedException` | the assembly of the context or result type has no file on disk, and the call has to compile (a call that runs a stored entry compiles nothing and does not check) | through the returned task |
| `ScriptCompilationException` | the script does not compile | through the returned task |
| `ScriptCacheMismatchException` | the cache entry was compiled for other types | through the returned task |
| `OperationCanceledException` | the token was cancelled | through the returned task |
| anything else | thrown by the script or by a delegate of the context, unchanged | through the returned task |

The difference between "thrown by the call" and "through the returned task" matters only if you keep the task without awaiting it right away: argument and usage errors are thrown before any task exists. With a plain `await`, you catch everything in the same `try`.

An exception thrown by the script arrives unchanged, but holding on to it keeps the script's code loaded; see [Memory and lifetime](#memory-and-lifetime). To see script line numbers in its stack trace, see [Debug information](#debug-information).

## Cancellation

`RunAsync` takes an optional `CancellationToken`. Without one, the call waits for the script to end, however long it takes.

**Cancelling the token only stops the wait. It does not stop the script.** When the token is cancelled while the script runs, the call stops waiting and throws `OperationCanceledException`, but the script goes on running in the background until it ends by itself. Its code stays loaded until then, and an exception it throws afterwards is observed and dropped. ScriptBeam cannot stop a running script: .NET has no safe way to abort code. A script that has not started yet when the token is cancelled does not start.

**To really stop a script, the host puts the same token in the context, and the script and the context's delegates honour it.** Add a member such as `public CancellationToken Cancellation { get; init; }` to the context, and pass the token to the call and to the context:

<!-- example: cancellation-cooperative -->
```csharp
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

var context = new DiscountContext
{
    Order = new Order { Id = "o-1", Total = 1200m },
    Cancellation = timeout.Token, // the same token as the call's
};

try
{
    decimal discount = await engine.RunAsync<DiscountContext, decimal>(script, context, cancellationToken: timeout.Token);
}
catch (OperationCanceledException)
{
    // The call stopped waiting, and the script stopped as well, because it honours the token.
}
```

The script passes the token to everything that waits or loops:

<!-- script: cancellation-cooperative-script -->
```csharp
// Stands for any long piece of work: the wait ends as soon as the token is cancelled.
await Task.Delay(-1, Cancellation);
return 0m;
```

When the token is cancelled, `Task.Delay` throws, the script ends, and its code is unloaded. A script that loops can call `Cancellation.ThrowIfCancellationRequested()` on each pass. Delegates of the context should honour the token too, for example by capturing it in the lambda that builds them: `IsBlockedAsync = id => blocklist.ContainsAsync(id, timeout.Token)`.

Other details:

- A token that is already cancelled stops the call before anything else happens: no cache read, no compilation.
- The token is also passed to the compilation and to the cache operations.
- **Where the script runs.** With a token that can be cancelled, the script starts on the thread pool, so that a script or a delegate that blocks synchronously cannot keep the call from stopping its wait. With no token (or one that cannot be cancelled), the script starts within the call itself: on the caller's thread when no cache key is given or the cache answers at once. After a cache operation that had to wait, the call continues on whichever thread completed that operation, usually a thread-pool thread, and the script starts there. In every case the script starts on the default task scheduler, not on the caller's `TaskScheduler`, and runs without the caller's synchronization context, so its continuations go back to neither: after an `await` that actually waits, the script usually continues on the thread pool. This matters to callers that run inside a custom scheduler. A delegate of the context that must run on a particular thread, such as a UI thread, has to marshal there itself.
- **Where the compilation runs.** Compiling happens inside the call to `RunAsync`, with or without a token: on the thread that makes the call, unless a cache read had to wait first, in which case it runs on whichever thread completed that read, usually a thread-pool thread. Without a cache key, or when the cache answered at once, a call that has to compile therefore holds its caller's thread for the whole compilation: to compile several scripts in parallel, or to keep a UI thread free, start each call with `Task.Run`.

## Debug information

By default, scripts are compiled without debug information, and the stack trace of an exception thrown by a script has no line numbers for the script's frames. Set `EmitDebugInformation` to get them. With this script, which uses the `RateFor` delegate of [The context object](#the-context-object):

<!-- script: debug-information-script -->
```csharp
var rate = RateFor(Customer.Country);

if (rate <= 0m)
    throw new InvalidOperationException($"No rate for {Customer.Country}.");

return Order.Total * rate;
```

<!-- example: debug-information -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions
{
    EmitDebugInformation = true,
});

try
{
    await engine.RunAsync<DiscountContext, decimal>(script, context);
}
catch (InvalidOperationException ex)
{
    // Log the text, not the exception object: a held exception keeps the script's code loaded.
    logger.LogError("The discount script failed: {Error}", ex.ToString());
    // The text contains: at Script.<<Initialize>>d__0.MoveNext() in script.csx:line 4
}
```

The script is always named `script.csx`. Scripts are compiled with optimizations, so for an exception thrown from inside an expression the line can be that of a neighbouring statement; a `throw` statement is reported on its own line.

### Debug information and the cache

The setting affects compilation only. A cache entry carries debug information if the engine that compiled it had the setting on, and any engine runs it as it is, whatever that engine's own setting.

## References and imports

A script can use:

- the assemblies of the shared .NET framework (`Microsoft.NETCore.App`);
- the assemblies in `ScriptEngineOptions.References`;
- the assemblies that define the context type and the result type, and their generic type arguments.

Nothing else, even if the application has it loaded. The point is a predictable set that you declare, not a security measure (see [Security](#security)). The consequence: when a member of the context uses a type from an assembly outside that set, the script does not compile, and the error names the assembly to add.

<!-- example: references -->
```csharp
var context = new PricingContext { Order = new Order { Total = 1200m } };

var engine = new ScriptEngine();
try
{
    await engine.RunAsync<PricingContext, decimal>("Order.Total * Settings.Value.Rate", context);
}
catch (ScriptCompilationException ex)
{
    // ex.Errors holds CS0012: The type 'IOptions<>' is defined in an assembly that is not referenced.
    // You must add a reference to assembly 'Microsoft.Extensions.Options, Version=10.0.0.0, ...'.
}

// The fix: reference the assembly.
var fixedEngine = new ScriptEngine(new ScriptEngineOptions
{
    References = { typeof(IOptions<>).Assembly },
});
decimal discount = await fixedEngine.RunAsync<PricingContext, decimal>("Order.Total * Settings.Value.Rate", context);
// 120.00

public class PricingContext
{
    public Order Order { get; init; } = new();

    // IOptions<T> comes from Microsoft.Extensions.Options, which is not part of the .NET framework.
    public IOptions<PricingSettings> Settings { get; init; } = Options.Create(new PricingSettings());
}

public class PricingSettings
{
    public decimal Rate { get; set; } = 0.10m;
}
```

The same holds for ASP.NET Core types: they live in a separate shared framework (`Microsoft.AspNetCore.App`), so add their assemblies to `References` too.

Each referenced assembly must be a file on disk. An assembly loaded from memory, or a single-file publish, where the framework assemblies have no files, is not supported: the constructor throws `NotSupportedException` for an assembly in `References` or for the framework, and a call that has to compile fails with `NotSupportedException` for the assembly of a context or result type. A call that runs a stored entry compiles nothing and does not check.

**Imports** are the namespaces every script can use without a `using` line. `ScriptEngineOptions.Imports` starts with `System`, `System.Collections.Generic`, `System.Linq` and `System.Threading.Tasks`; add to it or remove from it before constructing the engine, for example `Imports = { "System.Text", "Shop.Pricing" }`. A script can also start with its own `using` lines.

## Security

**Scripts are trusted code.** There is no sandbox. A script runs inside your process, with its permissions, and can do anything C# can: read and write files, open network connections, use reflection to reach any loaded type, start threads, end the process. The set of references and the members of the context shape what is convenient for a script; they do not restrict what is possible. Run only scripts written by people you would let change the application's code.

**The cache is trusted too.** The cache stores compiled code, and an entry is run without any integrity check: whoever can write to the cache can run code in every process that reads it. Protect it as you protect your deployment: restrict network access to it, require authentication, and do not share it with other applications.

A script that never ends cannot be stopped (see [Cancellation](#cancellation)), and a script that overflows the stack ends the process, as any .NET code does.

## Limitations

What this version does not do:

- **One script per call.** Scripts cannot be chained, and no state carries over from one call to the next.
- **No in-memory cache of loaded code.** Every call loads the script and unloads it afterwards; the cache stores compiled bytes, not loaded code.
- **No sandbox.** See [Security](#security).
- **No forced stop.** A running script stops only if it honours a token; see [Cancellation](#cancellation).
- **No `#r` or `#load` directives** in scripts.
- **No dependency injection helpers.** Register the engine yourself, as a singleton.
- **.NET 10 only.**
- **No code for a specific cache.** Any `IDistributedCache` works; wiring it is the host's job.
- **No detection of entries compiled against other versions of your assemblies.** Put versions in your keys; see [Caching](#caching).
- **Assemblies must be files on disk.** Single-file publish and in-memory assemblies are not supported.
- **References are read once.** The metadata of an assembly is read once per file path and kept for the life of the process, so an assembly file replaced at the same path while the process runs is not picked up.

## Agent skills

The repository contains skills that teach an AI coding agent to use ScriptBeam well. Each is a folder with a `SKILL.md` file that starts with YAML front matter (`name`, `description`); copy the folders you want into the skills folder of your agent.

- [`scriptbeam`](https://github.com/ngwes/ScriptBeam/tree/main/skills/scriptbeam): what the library is, when to reach for it and when not, install, the smallest working example, and which skill to read next.
- [`writing-scripts`](https://github.com/ngwes/ScriptBeam/tree/main/skills/writing-scripts): the script dialect, with context members, `return`, `await`, imports, what is not supported and how results convert.
- [`context-design`](https://github.com/ngwes/ScriptBeam/tree/main/skills/context-design): designing the context type, with data, delegates as capabilities, the visibility rule, references and passing a cancellation token.
- [`caching`](https://github.com/ngwes/ScriptBeam/tree/main/skills/caching): keys that carry a version, wiring `IDistributedCache`, mismatches, fallback and `OnCacheError`, expiry.
- [`memory-and-lifetime`](https://github.com/ngwes/ScriptBeam/tree/main/skills/memory-and-lifetime): the unload model, what keeps code loaded, what cancellation does, and what to do and not to do.
- [`troubleshooting`](https://github.com/ngwes/ScriptBeam/tree/main/skills/troubleshooting): each exception the library and the runtime can produce here, its cause and its fix, and debug information.

## License

ScriptBeam is licensed under the [Apache License 2.0](https://github.com/ngwes/ScriptBeam/blob/main/LICENSE). Copyright ngwes; see [NOTICE](https://github.com/ngwes/ScriptBeam/blob/main/NOTICE).
