using System.Runtime.CompilerServices;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;
using Xunit.Abstractions;

namespace ScriptBeam.Tests.MemoryGuarantee;

// Workloads that must leave no script code loaded and no load context behind. Each workload runs a small slice of
// itself first, so that one-time costs of the process are paid before the number of load contexts is recorded.
[Collection(MemoryCollection.Name)]
[Trait("Category", "Memory")]
public class MemoryGuaranteeTests(ITestOutputHelper output)
{
    // How long the loaded scripts may take to go once a workload ends. Only a failing test waits that long.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(30);

    private const string ThrowingScript = "var a = 1;\nthrow new InvalidOperationException(\"boom\");";

    private static readonly string CompilationError = typeof(ScriptCompilationException).FullName!;

    [Fact]
    public async Task Distinct_scripts_without_a_cache_leave_nothing_loaded()
    {
        var engine = new ScriptEngine();
        Assert.Equal(10, await RunDistinctAsync(engine, first: 100, count: 10));
        var baseline = Memory.TotalContexts();

        Assert.Equal(100, await RunDistinctAsync(engine, first: 0, count: 100));

        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task Cached_executions_leave_nothing_loaded()
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });
        Assert.Equal(10, await RunCachedAsync(engine, count: 10));
        var baseline = Memory.TotalContexts();

        Assert.Equal(2000, await RunCachedAsync(engine, count: 2000));

        Assert.Equal(20, cache.Sets);
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task Concurrent_executions_leave_nothing_loaded()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = new RecordingCache() });
        Assert.Equal(10, (await RunConcurrentAsync(engine, workers: 2, runsPerWorker: 5)).Right);
        var baseline = Memory.TotalContexts();

        var (right, mostInFlight) = await RunConcurrentAsync(engine, workers: 16, runsPerWorker: 100);

        Assert.Equal(1600, right);
        Assert.True(mostInFlight >= 2, $"At most {mostInFlight} script ran at a time.");
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task Scripts_that_throw_leave_nothing_loaded()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = new RecordingCache() });
        Assert.Equal(10, await RunThrowingAsync(engine, count: 10));
        var baseline = Memory.TotalContexts();

        Assert.Equal(100, await RunThrowingAsync(engine, count: 100));

        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task Texts_that_do_not_compile_leave_nothing_loaded()
    {
        var engine = new ScriptEngine();
        Assert.Equal(10, await RunInvalidAsync(engine, first: 50, count: 10));
        var baseline = Memory.TotalContexts();

        Assert.Equal(50, await RunInvalidAsync(engine, first: 0, count: 50));

        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task Executions_with_debug_information_leave_nothing_loaded()
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = new RecordingCache(), EmitDebugInformation = true });
        Assert.Equal(10, await RunDebugAsync(engine, count: 10));
        var baseline = Memory.TotalContexts();

        Assert.Equal(60, await RunDebugAsync(engine, count: 60));

        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    // Compiling a script leaves a trace in four static tables of the C# parser, each fixed at 65,536 slots: a cache of
    // syntax nodes, shared tables of tokens and of trivia, and a string table. Each compilation fills a few slots, about
    // 320 bytes of managed heap for a text not seen before and 90 to 100 bytes for the same text compiled again; once
    // the tables are full, entries are overwritten, never added, and the heap stays flat. The ceiling depends on the
    // size of the scripts, not on their number: with 200 distinct literals per script, the heap rose by about 13 MB and
    // then stayed within 0.02 MB over 1,600 more scripts. This test does not reach that ceiling; it checks a bound that
    // is far above what the tables add to a batch (about 75 KB) and below what keeping the bytes of every compiled
    // script would add (about 900 KB).
    [Fact]
    public async Task Heap_growth_over_a_batch_of_distinct_scripts_stays_below_the_size_of_their_compiled_bytes()
    {
        const int Batch = 250;
        const long Bound = 512 * 1024;
        var engine = new ScriptEngine();
        Assert.Equal(50, await RunDistinctAsync(engine, first: 1000, count: 50));
        var baseline = Memory.TotalContexts();

        Assert.Equal(Batch, await RunDistinctAsync(engine, first: 1050, count: Batch));
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        var first = GC.GetTotalMemory(forceFullCollection: true);

        Assert.Equal(Batch, await RunDistinctAsync(engine, first: 1050 + Batch, count: Batch));
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
        var second = GC.GetTotalMemory(forceFullCollection: true);

        output.WriteLine($"Managed heap after the first batch: {first:N0} bytes; after the second: {second:N0} bytes; growth: {second - first:N0} bytes.");
        Assert.True(second - first <= Bound, $"The managed heap grew by {second - first:N0} bytes over {Batch} distinct scripts.");
        Assert.Equal(baseline, Memory.TotalContexts());
    }

    [Fact]
    public async Task A_result_that_holds_a_script_lambda_keeps_the_code_loaded_until_dropped()
    {
        var holder = new object?[1];
        await HoldLambdaAsync(new ScriptEngine(), holder);

        Assert.Equal(1, Memory.LoadedScripts());
        Assert.Equal(2, CallHeld(holder, 1));

        holder[0] = null;
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    [Fact]
    public async Task A_caught_script_exception_keeps_the_code_loaded_until_dropped()
    {
        var holder = new object?[1];
        await HoldExceptionAsync(new ScriptEngine(), holder);

        Assert.Equal(1, Memory.LoadedScripts());

        holder[0] = null;
        Assert.True(await Memory.WaitForNoScriptsAsync(Settle));
    }

    // Runs `Order.Total > i ? 1 : 0` for every i from first to first + count - 1, each a new text compiled and run once,
    // and returns how many results were right.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunDistinctAsync(ScriptEngine engine, int first, int count)
    {
        var context = new OrderContext { Order = new Order { Total = 150m } };
        var right = 0;
        for (var i = first; i < first + count; i++)
        {
            if (await engine.RunAsync<OrderContext, int>($"Order.Total > {i} ? 1 : 0", context) == (150 > i ? 1 : 0))
            {
                right++;
            }
        }

        return right;
    }

    // Runs count times over 20 keys, each key always with the same text, and returns how many results were right.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunCachedAsync(ScriptEngine engine, int count)
    {
        var context = new OrderContext { Order = new Order { Total = 10m } };
        var right = 0;
        for (var i = 0; i < count; i++)
        {
            var key = i % 20;
            if (await engine.RunAsync<OrderContext, decimal>($"Order.Total + {key}", context, $"order:{key}") == 10m + key)
            {
                right++;
            }
        }

        return right;
    }

    // Each worker runs its share in sequence while the workers run in parallel. Every sixteenth run has no key, the
    // others use one of 8 keys. Every other worker passes a token that can be cancelled. Every script first calls the
    // context's gate, which counts the scripts in flight; the first one waits there until a second script has started,
    // so that the runs are known to overlap. Returns how many results were right and the most scripts seen in flight.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(int Right, int MostInFlight)> RunConcurrentAsync(ScriptEngine engine, int workers, int runsPerWorker)
    {
        var right = new int[1];
        var inFlight = new int[1];
        var mostInFlight = new int[1];
        var waited = new int[1];
        var overlap = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new OrderContext
        {
            Order = new Order { Total = 10m },
            Gate = () =>
            {
                var now = Interlocked.Increment(ref inFlight[0]);
                int seen;
                while ((seen = Volatile.Read(ref mostInFlight[0])) < now && Interlocked.CompareExchange(ref mostInFlight[0], now, seen) != seen)
                {
                }

                if (now >= 2)
                {
                    overlap.TrySetResult();
                }

                return Interlocked.Exchange(ref waited[0], 1) == 0 ? overlap.Task.WaitAsync(Settle) : Task.CompletedTask;
            },
        };

        await Parallel.ForEachAsync(
            Enumerable.Range(0, workers),
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            async (worker, token) =>
            {
                for (var run = 0; run < runsPerWorker; run++)
                {
                    var key = (worker + run) % 8;
                    var cacheKey = run % 16 == 0 ? null : $"order:{key}";
                    var result = await engine.RunAsync<OrderContext, decimal>(
                        $"await Gate();\nreturn Order.Total + {key};", context, cacheKey, worker % 2 == 0 ? token : CancellationToken.None);
                    Interlocked.Decrement(ref inFlight[0]);
                    if (result == 10m + key)
                    {
                        Interlocked.Increment(ref right[0]);
                    }
                }
            });

        return (right[0], mostInFlight[0]);
    }

    // Runs a script that throws, count times, every other time stored under a key, and returns how many times the
    // script's own exception arrived.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunThrowingAsync(ScriptEngine engine, int count)
    {
        var right = 0;
        for (var i = 0; i < count; i++)
        {
            var cacheKey = i % 2 == 0 ? "order:throws" : null;
            var info = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(ThrowingScript, new OrderContext(), cacheKey));
            if (info.TypeName == "System.InvalidOperationException" && info.Message == "boom")
            {
                right++;
            }
        }

        return right;
    }

    // Runs texts that do not compile and returns how many calls failed with a compilation error.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunInvalidAsync(ScriptEngine engine, int first, int count)
    {
        var right = 0;
        for (var i = first; i < first + count; i++)
        {
            var info = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>($"Order.Totl > {i} ? 1 : 0", new OrderContext()));
            if (info.TypeName == CompilationError)
            {
                right++;
            }
        }

        return right;
    }

    // Even runs use one of five keys (0, 2, 4, 6, 8), odd runs use no key. Runs with key 8 (stored) and 9 (not stored)
    // throw from line 2 of the script, and count as right only if the stack trace names that line, which takes the
    // debug information. Returns how many runs were right.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunDebugAsync(ScriptEngine engine, int count)
    {
        var context = new OrderContext { Order = new Order { Total = 10m } };
        var right = 0;
        for (var i = 0; i < count; i++)
        {
            var key = i % 10;
            var cacheKey = i % 2 == 0 ? $"order:{key}" : null;
            if (key >= 8)
            {
                var info = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, decimal>(
                    $"var total = Order.Total;\nthrow new InvalidOperationException(\"boom {key}\");", context, cacheKey));
                if (info.Message == $"boom {key}" && info.StackTrace.Contains("script.csx:line 2", StringComparison.Ordinal))
                {
                    right++;
                }
            }
            else if (await engine.RunAsync<OrderContext, decimal>($"var total = Order.Total;\nreturn total + {key};", context, cacheKey) == 10m + key)
            {
                right++;
            }
        }

        return right;
    }

    // Keeps the script-defined lambda only in holder[0], so the test decides when the code can go.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldLambdaAsync(ScriptEngine engine, object?[] holder) =>
        holder[0] = await engine.RunAsync<OrderContext, Func<int, int>>("return x => x + 1;", new OrderContext());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallHeld(object?[] holder, int argument) => ((Func<int, int>)holder[0]!)(argument);

    // Keeps the exception thrown by the script only in holder[0].
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task HoldExceptionAsync(ScriptEngine engine, object?[] holder)
    {
        try
        {
            await engine.RunAsync<OrderContext, int>(ThrowingScript, new OrderContext());
        }
        catch (InvalidOperationException exception)
        {
            holder[0] = exception;
        }
    }
}
