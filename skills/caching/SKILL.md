---
name: caching
description: Use when ScriptBeam should keep compiled scripts in an IDistributedCache (Redis, SQL Server, in memory) so that later calls skip compiling, when choosing the cacheKey passed to ScriptEngine.RunAsync, or when setting Cache, CacheEntryOptions, OnCacheError or CacheTimeout.
---

ScriptBeam can store the compiled bytes of a script in any `IDistributedCache`, under a key you pass to `RunAsync`. Later calls with that key, in this process or in any other that shares the cache, run the stored script instead of compiling.

## What a key does

- No `cacheKey`: the cache is not touched. The script is compiled, run and unloaded.
- With a `cacheKey`: the entry is read. If it exists and is readable, the stored script runs: **the text you pass is neither compiled nor compared with it.** Otherwise the text is compiled, written under the key, and run.
- Every run still loads and unloads the code. The cache holds bytes, not loaded code.
- A key with no `Cache` configured makes the call throw `InvalidOperationException`; an empty key, `ArgumentException`.

## Wiring

<!-- example: caching/wiring -->
```csharp
IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

var engine = new ScriptEngine(new ScriptEngineOptions
{
    Cache = cache,
    CacheEntryOptions = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromDays(7) },
    CacheTimeout = TimeSpan.FromMilliseconds(500),
    OnCacheError = error => Console.Error.WriteLine($"Script cache failed, compiling instead: {error.Message}"),
});
```

In an application, pass the `IDistributedCache` the host already registers, such as Redis or SQL Server. `MemoryDistributedCache` keeps entries inside one process and comes from the `Microsoft.Extensions.Caching.Memory` package, which ScriptBeam does not bring.

| Option | Effect |
|---|---|
| `Cache` | Where entries are read and written. |
| `CacheEntryOptions` | Passed to every write. Set an expiry, so that entries under keys you no longer use go away. |
| `CacheTimeout` | How long a read or a write may take before it counts as failed. One second by default. `Timeout.InfiniteTimeSpan` waits without limit, and then only your cancellation token ends a read that hangs. Any other value must be greater than zero and at most 4,294,967,294 milliseconds (about 49.7 days), or the `ScriptEngine` constructor throws `ArgumentOutOfRangeException`. |
| `OnCacheError` | Receives the exception of each failed read or write. Without it the failure is dropped, and a dead cache goes unnoticed. |

## Choosing the key

The key alone decides which compiled script runs, so build it from everything the compiled code depends on:

- **the script text**, as a hash, so that an edited script gets a new key;
- **the context and result types**, as a prefix, so that one key never serves two pairs of types;
- **the build of every assembly scripts compile against** besides .NET: those of the context type, of the result type, of their generic arguments and array element types, and those in `References`. Domain types often live in an assembly of their own, which must then be in `References`. The check ScriptBeam makes on a stored entry compares only type names and simple assembly names, without versions, while the stored code refers to the exact assembly versions it was compiled against. ScriptBeam cannot tell an entry from another build: it runs it, and .NET fails only where something the script uses has changed or gone.

<!-- example: caching/key -->
```csharp
static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

var options = new ScriptEngineOptions { Cache = cache, References = { typeof(Order).Assembly } };
var engine = new ScriptEngine(options);

// Once, at startup. Add the result type's assembly, and those of generic arguments, when they are your own.
string build = Hash(string.Join(",", options.References
    .Append(typeof(DiscountContext).Assembly)
    .Distinct()
    .Select(assembly => assembly.ManifestModule.ModuleVersionId)));

string key = $"discount/{build}/{Hash(code)}";
decimal discount = await engine.RunAsync<DiscountContext, decimal>(code, context, cacheKey: key);
```

- A module version id changes whenever its assembly is rebuilt with changes, so a deploy that changes one of the assemblies in the key gets new keys and compiles each script again on its first use. A deploy that changes none of them keeps the keys, and the stored entries with them.
- `Hash(code)` does not change while the text does not: compute it once, when the script is saved, and store it with the script.
- Engines with different options (`Imports`, `References`, `EmitDebugInformation`) compile differently: give each its own prefix when they share a cache.

Do not key on a rule's id alone (`"discount:42"`). After the rule's text is edited, the old compiled script keeps running under that key until the entry expires; after a deploy that changes the types scripts use, the old entry may fail while it runs.

## When the cache misbehaves

- **Unreadable entry** (corrupt bytes, unknown format, bytes that do not load): compiled again and overwritten, with no error.
- **Backend that throws or exceeds `CacheTimeout`**: the call compiles the script and succeeds. The exception (a `TimeoutException` for a timeout) goes to `OnCacheError`; a callback that throws does not fail the call. After a failed read, the same call does not write.
- **Your token cancelled during a cache read or write**: not a cache failure. `OperationCanceledException` reaches you.
- **Entry compiled for another `TContext` or `TResult`**: `ScriptCacheMismatchException`, whose `CacheKey` names the key. The script is not compiled again; fix the key.
- **Concurrent first calls with the same key**: each may compile and write. All of them succeed, and later calls read the entry.

## Debug information

An entry runs as it was stored: with script line numbers in stack traces if it was compiled with `EmitDebugInformation`, without them otherwise, whatever the setting of the engine that reads it. After turning `EmitDebugInformation` on, change your keys to get line numbers from cached scripts.

## Trust

Whoever can write to the cache can run code in your process: a stored entry runs without being compared to any text, and carries no integrity check. Give write access to the cache only to the applications that run the scripts.

## Read next

- `memory-and-lifetime`: how the code of every run, cached or not, is unloaded, and what keeps it loaded.
- `troubleshooting`: `ScriptCacheMismatchException`, a changed script that does not take effect, `FileLoadException` or `MissingMethodException` from a cached script.
