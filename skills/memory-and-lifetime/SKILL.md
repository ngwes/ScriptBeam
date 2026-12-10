---
name: memory-and-lifetime
description: Use when ScriptBeam runs in a long-lived process (a web server, a background worker) and memory must stay bounded, such as deciding what a script may return, handling the exception of a failed call, cancelling a call while its script runs, investigating memory that grows with script runs, or writing a test that checks script code is unloaded.
---

Every call to `RunAsync` loads the compiled script into a new collectible load context, runs it, and unloads that context as soon as the script's task completes, whether the script returned or threw. The engine keeps nothing of a script between calls. The code is then freed at a later garbage collection, not at the end of the call, and only if nothing still references it.

As long as nothing holds script code, no script assembly or load context stays loaded once its script has ended, however many calls and distinct scripts there are, so memory stays bounded. Two costs remain, and neither grows without limit:

- The metadata of the framework and of the referenced assemblies is read once and kept for the life of the process.
- The C# compiler keeps four static tables in its parser, each fixed at 65,536 slots: a cache of syntax nodes, shared tables of tokens and of trivia, and a string table. Each compilation fills a few slots, so the managed heap grows by a few hundred bytes per compilation (about 320 bytes for a text not seen before, about 90 to 100 bytes for the same text compiled again) until the tables are full; then entries are overwritten, never added, and the heap stays flat. The ceiling depends on how large the scripts are, not on how many are compiled: a few megabytes with small scripts. In a deliberately extreme measurement, with scripts of 200 distinct literals each, the heap rose by about 13 MB and then stayed within ±0.02 MB over 1,600 more scripts. Running a cached script compiles nothing and adds nothing.

## What keeps a script's code loaded

| What is held | Why | Do instead |
|---|---|---|
| A result that contains script code: a lambda, or an instance of a class the script declares | Its code lives in the script's assembly | Return data: numbers, strings, your own types |
| An exception from the call, kept in a list, an in-memory log buffer or a faulted task | Its stack trace points into the script | Keep `exception.ToString()` |
| A script still running: after a cancelled call, or work the script started and did not await | The running code is the script's | Give the script a token to honour; await all work |
| Nothing, but no garbage collection has run yet | Code is freed by a collection | Nothing. Do not force collections in production |

### Return data, not code

<!-- example: memory-and-lifetime/return-data -->
```csharp
// Do not: the lambda is script code, so the script stays loaded for as long as `apply` is reachable.
Func<decimal, decimal> apply = await engine.RunAsync<DiscountContext, Func<decimal, decimal>>(
    "total => total * RateFor(Customer.Country)", context);

// Do: the script returns data and the host does the rest.
decimal rate = await engine.RunAsync<DiscountContext, decimal>("RateFor(Customer.Country)", context);
decimal discount = order.Total * rate;
```

### Keep the text of an exception, not the exception

An exception from a call keeps the script loaded when it was thrown by the script, and also when a delegate of the context threw it while the script ran:

<!-- example: memory-and-lifetime/exceptions -->
```csharp
string? failure = null;
try
{
    discount = await engine.RunAsync<DiscountContext, decimal>(rule, context);
}
catch (Exception ex)
{
    failure = ex.ToString(); // a string; holding `ex` would keep the script loaded
}
```

Logging the exception is fine when the logger writes it out and lets it go. Anything that keeps the object keeps the script.

### Leave nothing running

A script must finish all its work before it returns. Work it starts and does not await is script code that runs after the call has returned, and it keeps the script loaded until it ends:

<!-- script: memory-and-lifetime/background-work -->
```csharp
// Do not: this lambda is script code that runs after the call has returned.
_ = Task.Run(async () => Log($"blocked: {await IsBlockedAsync(Customer.Id)}"));
return Order.Total * 0.05m;
```

## Cancellation

**Cancelling the token stops the wait, not the script.** The call throws `OperationCanceledException`; the script runs on until it ends by itself, and its code stays loaded until then. An exception the script throws after that is observed and dropped: nobody sees it. A script that has not started yet when the token is cancelled does not start.

<!-- example: memory-and-lifetime/cancellation -->
```csharp
async Task<decimal?> DiscountOrNullAsync(string rule, DiscountContext context, CancellationToken cancellationToken)
{
    try
    {
        return await engine.RunAsync<DiscountContext, decimal>(rule, context, cancellationToken: cancellationToken);
    }
    catch (OperationCanceledException)
    {
        // Only the wait stopped: the script runs on, and stays loaded, until it ends by itself.
        return null;
    }
}
```

To really stop a script, put the same token in the context and have the script and the delegates honour it (`context-design` shows how). A token that is already cancelled when you call stops the call before the script starts.

## Checking it in a test

Compiled scripts are assemblies named `script_` followed by a GUID. Count the ones still loaded after forcing collections:

<!-- example: memory-and-lifetime/count-loaded -->
```csharp
static int LoadedScripts()
{
    for (var i = 0; i < 10; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    return AppDomain.CurrentDomain.GetAssemblies()
        .Count(assembly => assembly.GetName().Name?.StartsWith("script_", StringComparison.Ordinal) == true);
}
```

- Code can take more than one collection to go: poll the count for a few seconds before failing.
- Do not count `AssemblyLoadContext.All`: a load context leaves that list the moment it is unloaded, while its code may still be loaded.
- Run these tests one at a time, apart from other tests that run scripts, or their scripts end up in your count.
- In the test, keep anything that may hold script code (a result, a caught exception) inside a helper method marked `[MethodImpl(MethodImplOptions.NoInlining)]` that returns only plain data, so that no local variable keeps it alive.

## Read next

- `context-design`: putting a cancellation token in the context.
- `troubleshooting`: memory that does not go down, by symptom.
