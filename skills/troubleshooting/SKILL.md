---
name: troubleshooting
description: Use when code that calls ScriptBeam fails or misbehaves, such as a ScriptCompilationException (CS0012, CS0246, CS0103, CS1061, CS0029, CS0201), a ScriptCacheMismatchException, an ArgumentException, InvalidOperationException or NotSupportedException from RunAsync, an edited script that still behaves the old way, a FileLoadException, MissingMethodException, MissingFieldException or TypeLoadException from a cached script, memory that does not go down, a cancelled call whose script keeps running, or a stack trace with no script line.
---

Find the symptom below; each gives what you see, the cause and the fix.

Errors reach you in two ways. Argument and usage errors (`ArgumentNullException`, `ArgumentException`, `InvalidOperationException`) are thrown by the call to `RunAsync` itself. Everything else comes through the returned task: compile errors, a cache mismatch, `NotSupportedException` for a context or result type whose assembly has no file, cancellation, and whatever the script or a context delegate throws, unchanged.

## `ScriptCompilationException`

**Seen:** `The script has 1 compile error(s). First: CS0103 at line 2, column 8: The name 'y' does not exist in the current context`. The message names the first error; `Errors` lists all of them, with line and column counted from 1 in the script text.

**Cause and fix**, by compiler id:

| Id | Cause | Fix |
|---|---|---|
| `CS0012`, "The type 'X' is defined in an assembly that is not referenced" | A type the script uses, usually through a context member, comes from an assembly scripts do not reference (`context-design` lists the ones they do) | Add that assembly, such as `typeof(X).Assembly`, to `ScriptEngineOptions.References` |
| `CS0246`, type or namespace not found | Its namespace is not imported | Add the namespace to `Imports`, or a `using` at the top of the script |
| `CS1061` on an extension method | The namespace of the extension method is not imported | Add it to `Imports` |
| `CS0103`, the name does not exist | A misspelt name, or a context member that is not public | Fix the name, or make the member public |
| `CS0029`, cannot convert | The script's value has no implicit conversion to `TResult` | Convert in the script, or ask for another `TResult` |
| `CS0201`, only assignment, call… can be used as a statement | The final expression ends with `;` | Drop the `;`, or write `return` |
| `CS7099` or `CS8099` | `#r` or `#load` in the script | Add assemblies to `References`; pass shared logic through the context |

## A change to `Imports` or `References` has no effect

**Seen:** you added a namespace or an assembly to the options, and the same compile error comes back.

**Cause:** the engine read its options when it was constructed; later changes have no effect on it.

**Fix:** build the engine with the final options.

## `ScriptCacheMismatchException`

**Seen:** `The cache entry 'K' was compiled for context 'A' and result 'B', but the call asked for context 'C' and result 'D'.`

**Cause:** the key is used with another `TContext` or `TResult` than the stored entry, for example a key without a prefix for its types, or a result type changed by a deploy while the key stayed. The script is not compiled again.

**Fix:** give every pair of types its own key prefix (`caching`). Only for a one-off stale entry, such as one left by a deploy that changed the result type, remove it so that the next call compiles:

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

If two pairs of types really share a key, removing the entry makes them evict each other on every call: fix the key instead.

## An edited script still behaves the old way

**Seen:** after the script's text was changed, calls still give the old results.

**Cause:** the call runs under the same `cacheKey` as before. When an entry exists under the key, the stored compiled script runs; the text you pass is neither compiled nor compared with it.

**Fix:** build keys from a hash of the text (`caching`). Entries already stored under old keys run until they expire or are removed.

## `FileLoadException`, `MissingMethodException`, `MissingFieldException` or `TypeLoadException` from a cached script

**Seen:** thrown while a script runs from the cache, typically after a deploy or a rollback, while the same script without a key works.

**Cause:** the entry was compiled against another build of your assemblies. The check ScriptBeam makes on a stored entry compares only type names and simple assembly names, without versions, while the stored code refers to the exact assembly versions it was compiled against. .NET fails where the script reaches what changed, and that exception reaches you unchanged. A `FileLoadException`, `TypeLoadException` or `BadImageFormatException` raised while the entry is being loaded and its entry point located is not thrown at all: the entry counts as unreadable, is compiled again and overwritten. Only a failure that surfaces once the script runs reaches you.

**Fix:** put the build of every assembly scripts compile against in the key (`caching`), or clear the cache when you deploy.

## `ArgumentException`: "The type '…' is not visible outside its assembly"

**Seen:** the call to `RunAsync` throws at once, naming the context or result type.

**Cause:** that type, or one of its generic arguments, is not public (`context-design` has the rule).

**Fix:** make it public.

## `ArgumentNullException`, `ArgumentException` or `InvalidOperationException` that escapes a task-based handler

**Seen:** one of these escapes code that handles errors through the tasks of the calls, such as `Task.WhenAll` over a `Select`.

**Cause:** these are thrown by the call before any task exists: `code` or `context` null, `code` empty or white space, `cacheKey` empty, or a `cacheKey` given to an engine without `Cache` (`InvalidOperationException`). `Task.WhenAll` over a `Select` gets the exception out of `Select` instead of a faulted task.

**Fix:** make each call inside an async lambda, so that every error arrives through its task:

<!-- example: troubleshooting/argument-errors -->
```csharp
var all = Task.WhenAll(rules.Select(async rule =>
    await engine.RunAsync<DiscountContext, decimal>(rule, new DiscountContext { Order = order })));

decimal[] discounts = await all; // an empty rule faults `all` with ArgumentException
```

## `NotSupportedException`: "The assembly '…' has no file on disk"

**Seen:** the message names the assembly that has no file.

**Cause:** ScriptBeam reads the framework and every assembly scripts use from files.
- A self-contained single-file publish has no framework files: the `ScriptEngine` constructor throws. It names `System.Private.CoreLib` when `References` is empty; otherwise it names the first assembly in `References`, because those are resolved first and have no file either.
- In a framework-dependent single-file publish, or for an assembly built in memory, your own assemblies have no files: the exception comes through the returned task and names the assembly of the context or result type, or comes from the constructor for an assembly in `References`.

**Fix:** publish the application as ordinary files, and reference assemblies loaded from files.

## Memory does not go down

**Seen:** memory, or the number of loaded assemblies whose names start with `script_`, grows with the calls and does not fall.

**Cause**, checked in this order:

1. **A held result** that contains script code: a lambda, or an instance of a class the script declares.
2. **A held exception** from a call, or a faulted task kept around: its stack trace points into the script.
3. **A script still running**: a cancelled call whose script has not ended, or work the script started and did not await.
4. **No collection yet**: script code is freed by a garbage collection, not at the end of the call.

**Fix:** drop what holds the code (`memory-and-lifetime`, which also has the code to count loaded scripts after forcing collections).

## A cancelled call whose script keeps running

**Seen:** `RunAsync` threw `OperationCanceledException`, yet the script's effects go on (delegates are called, lines are logged) and its code stays loaded.

**Cause:** cancelling the token stops the wait, not the script. The script runs until it ends by itself, and an exception it throws after the cancellation is observed and dropped. A script that has not started yet when the token is cancelled does not start, so this concerns scripts already running.

**Fix:** to really stop a script, put the same token in the context and have the script and the delegates honour it (`context-design`).

## A context delegate runs on the wrong thread

**Seen:** a delegate that touches a UI control, or relies on the caller's synchronization context, fails or runs on an unexpected thread.

**Cause:** a script never runs on the caller's synchronization context, and often not on the caller's thread (`context-design` says exactly where it runs).

**Fix:** a context delegate that needs a particular thread marshals there itself.

## A stack trace with no script line

**Seen:** the stack trace of an exception from a script shows the script's frames with no file name or line number.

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
