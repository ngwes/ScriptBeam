---
name: troubleshooting
description: Use when code that calls ScriptBeam fails or misbehaves, such as a ScriptCompilationException (CS0012, CS0246, CS0103, CS1061, CS0029, CS0201), a ScriptCacheMismatchException, an ArgumentException, InvalidOperationException or NotSupportedException from RunAsync, an edited script that still behaves the old way, a FileLoadException or MissingMethodException from a cached script, memory that does not go down, a cancelled call whose script keeps running, or a stack trace with no script line.
---

Find the symptom below; each gives what you see, the cause and the fix.

Errors reach you in two ways. Argument and usage errors (`ArgumentNullException`, `ArgumentException`, `InvalidOperationException`) are thrown by the call to `RunAsync` itself. Everything else comes through the returned task: compile errors, a cache mismatch, `NotSupportedException` for a context or result type whose assembly has no file, cancellation, and whatever the script or a context delegate throws, unchanged.

## `ScriptCompilationException`

**Seen:** `The script has 1 compile error(s). First: CS0103 at line 2, column 8: The name 'y' does not exist in the current context`. The message names the first error; `Errors` lists all of them, with line and column counted from 1 in the script text.

| Id | Cause | Fix |
|---|---|---|
| `CS0012`, "The type 'X' is defined in an assembly that is not referenced" | A type the script uses, usually through a context member, comes from an assembly scripts do not reference. They reference only the shared .NET framework, the assemblies of `TContext`, `TResult` and their generic arguments, and `References` | Add that assembly, such as `typeof(X).Assembly`, to `ScriptEngineOptions.References` |
| `CS0246`, type or namespace not found | Its namespace is not imported | Add the namespace to `Imports`, or a `using` at the top of the script |
| `CS1061` on an extension method | The namespace of the extension method is not imported | Add it to `Imports` |
| `CS0103`, the name does not exist | A misspelt name, or a context member that is not public | Fix the name, or make the member public |
| `CS0029`, cannot convert | The script's value has no implicit conversion to `TResult` | Convert in the script, or ask for another `TResult` |
| `CS0201`, only assignment, call… can be used as a statement | The final expression ends with `;` | Drop the `;`, or write `return` |
| `CS7099` or `CS8099` | `#r` or `#load` in the script | Add assemblies to `References`; pass shared logic through the context |

**Changed `Imports` or `References`, but the error stays:** the engine read its options when it was constructed, and later changes have no effect on it. Build the engine with the final options.

## `ScriptCacheMismatchException`

**Seen:** `The cache entry 'K' was compiled for context 'A' and result 'B', but the call asked for context 'C' and result 'D'.`

**Cause:** the key is used with another `TContext` or `TResult` than the stored entry, for example a key without a prefix for its types, or a result type changed by a deploy while the key stayed. The script is not compiled again.

**Fix:** give every pair of types its own key prefix (`caching`). To clear a stale entry, remove it; the next call compiles:

<!-- example: troubleshooting/mismatch -->
```csharp
try
{
    label = await engine.RunAsync<DiscountContext, string>(code, context, cacheKey: key);
}
catch (ScriptCacheMismatchException ex)
{
    await cache.RemoveAsync(ex.CacheKey);
    label = await engine.RunAsync<DiscountContext, string>(code, context, cacheKey: key);
}
```

## An edited script still behaves the old way

**Cause:** it runs under the same `cacheKey` as before. When an entry exists under the key, the stored compiled script runs; the text you pass is neither compiled nor compared with it.

**Fix:** build keys from a hash of the text (`caching`). Entries already stored under old keys run until they expire or are removed.

## `FileLoadException` or `MissingMethodException` from a cached script

**Seen:** thrown while a script runs from the cache, typically after a deploy or a rollback, while the same script without a key works.

**Cause:** the entry was compiled against another build of your assemblies. An entry records type names and simple assembly names, never versions, so ScriptBeam cannot tell; .NET fails when the script reaches what changed, and its exception reaches you unchanged.

**Fix:** put a build identity in the key (`caching`), or clear the cache when you deploy.

## `ArgumentException`: "The type '…' is not visible outside its assembly"

**Cause:** `TContext` or `TResult`, or one of their generic arguments, is not public. **Fix:** make it public.

## `ArgumentNullException`, `ArgumentException` or `InvalidOperationException` that escapes a task-based handler

**Cause:** these are thrown by the call before any task exists: `code` or `context` null, `code` empty or white space, `cacheKey` empty, or a `cacheKey` given to an engine without `Cache` (`InvalidOperationException`). Code that handles errors only through tasks misses them; `Task.WhenAll` over a `Select`, for instance, gets the exception out of `Select` instead of a faulted task.

**Fix:** make each call inside an async lambda, so that every error arrives through its task:

<!-- example: troubleshooting/argument-errors -->
```csharp
var all = Task.WhenAll(rules.Select(async rule =>
    await engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = order })));

decimal[] discounts = await all; // an empty rule faults `all` with ArgumentException
```

## `NotSupportedException`: "The assembly '…' has no file on disk"

**Cause:** scripts can reference only assemblies loaded from files. An assembly built in memory gives this from the engine's constructor when it is in `References`, and through the returned task when it defines the context or result type. A single-file publish gives it too, because the framework assemblies are not files there.

**Fix:** reference assemblies loaded from files, and do not publish the application as a single file.

## Memory does not go down

Check, in this order:

1. **A held result** that contains script code: a lambda, or an instance of a class the script declares.
2. **A held exception** from a call, or a faulted task kept around: its stack trace points into the script.
3. **A script still running**: a cancelled call whose script has not ended, or work the script started and did not await.
4. **No collection yet**: script code is freed by a garbage collection, not at the end of the call.

To measure, count the loaded assemblies whose names start with `script_` after forcing collections (`memory-and-lifetime` has the code).

## A cancelled call whose script keeps running

**Seen:** `RunAsync` threw `OperationCanceledException`, yet the script's effects go on (delegates are called, lines are logged) and its code stays loaded.

**Cause:** cancelling the token stops the wait, not the script. The script runs until it ends by itself, and an exception it throws after the cancellation is observed and dropped.

**Fix:** to really stop a script, put the same token in the context and have the script and the delegates honour it (`context-design`).

## A context delegate runs on the wrong thread

**Cause:** whatever follows the script's first `await` continues on the thread pool, never on the caller's synchronization context; with a token that can be cancelled, the script starts on the thread pool too.

**Fix:** a delegate that must run on a particular thread, such as a UI thread, marshals there itself.

## A stack trace with no script line

**Cause:** `EmitDebugInformation` is `false` by default, so no debug information is produced for scripts.

**Fix:** turn it on. Frames in the script then show `script.csx:line N`, with `N` counted in the script text:

<!-- example: troubleshooting/debug-information -->
```csharp
var engine = new ScriptEngine(new ScriptEngineOptions { EmitDebugInformation = true });

await engine.RunAsync<DiscountContext, decimal>(
    "var rate = RateFor(Customer.Country);\nthrow new InvalidOperationException(\"no rate\");", context);
// InvalidOperationException: no rate ... in script.csx:line 2
```

A cached entry keeps the debug information it was compiled with: change your keys after turning the option on.

## Read next

- `writing-scripts`, `context-design`, `caching`, `memory-and-lifetime`: the rules behind these fixes.
