using System.Runtime.CompilerServices;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Engine;

[Collection(MemoryCollection.Name)]
public class ScriptEngineLifetimeTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_stays_loaded_after_a_call_without_a_key(bool cancellable)
    {
        var engine = new ScriptEngine();

        Assert.Equal(20m, await RunDoubledAsync(engine, cacheKey: null, cancellable));

        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_stays_loaded_after_two_calls_with_a_key(bool cancellable)
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });

        Assert.Equal(20m, await RunDoubledAsync(engine, "k", cancellable));
        Assert.Equal(20m, await RunDoubledAsync(engine, "k", cancellable));

        Assert.Equal(1, cache.Sets);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_stays_loaded_after_a_script_that_throws(bool cancellable)
    {
        var engine = new ScriptEngine(new ScriptEngineOptions { EmitDebugInformation = true });
        using var cancellation = new CancellationTokenSource();

        var info = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(
            "var a = 1;\nthrow new InvalidOperationException(\"boom\");",
            new OrderContext(),
            cancellationToken: cancellable ? cancellation.Token : CancellationToken.None));

        Assert.Equal("boom", info.Message);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Nothing_stays_loaded_after_an_unreadable_stored_entry_is_compiled_again()
    {
        var cache = new RecordingCache();
        var broken = new CacheEntry(
            TypeIdentity.Of(typeof(OrderContext)),
            TypeIdentity.Of(typeof(decimal)),
            TestScripts.Compile<OrderContext, decimal>("Order.Total * 2") with { Assembly = [1, 2, 3] });
        cache.Seed("k", CacheEntrySerializer.Serialize(broken));
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });

        Assert.Equal(20m, await RunDoubledAsync(engine, "k", cancellable: false));

        Assert.Equal(1, cache.Sets);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task Nothing_stays_loaded_after_a_stored_script_that_throws()
    {
        var cache = new RecordingCache();
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache, EmitDebugInformation = true });
        const string Code = "var a = 1;\nthrow new InvalidOperationException(\"boom\");";

        var first = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(Code, new OrderContext(), "k"));
        var second = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(Code, new OrderContext(), "k"));

        Assert.Equal("boom", first.Message);
        Assert.Equal("boom", second.Message);
        Assert.Equal(1, cache.Sets);
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_cancelled_call_leaves_the_script_loaded_until_it_ends()
    {
        var release = new TaskCompletionSource();

        await CancelWhileTheScriptWaitsAsync(new ScriptEngine(), release);

        Assert.Equal(1, Memory.LoadedScripts());

        release.SetResult();
        Assert.True(await Memory.WaitForNoScriptsAsync());
    }

    [Fact]
    public async Task A_script_that_honours_the_token_ends_and_is_unloaded()
    {
        await CancelCooperativeScriptAsync(new ScriptEngine());

        // The script was running when the token was cancelled, and it ended because it observed the token.
        Assert.True(await Memory.WaitForNoScriptsAsync(SignalTimeout));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<decimal> RunDoubledAsync(ScriptEngine engine, string? cacheKey, bool cancellable)
    {
        using var cancellation = new CancellationTokenSource();
        return await engine.RunAsync<OrderContext, decimal>(
            "Order.Total * 2",
            new OrderContext { Order = new Order { Total = 10m } },
            cacheKey,
            cancellable ? cancellation.Token : CancellationToken.None);
    }

    // Starts a script that waits on its gate, cancels the call once the script is inside the gate, and checks that
    // the call stops waiting. The script keeps waiting until release completes.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task CancelWhileTheScriptWaitsAsync(ScriptEngine engine, TaskCompletionSource release)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new OrderContext
        {
            Gate = () =>
            {
                entered.TrySetResult();
                return release.Task;
            },
        };
        using var cancellation = new CancellationTokenSource();

        var call = engine.RunAsync<OrderContext, int>("await Gate();\nreturn 1;", context, cancellationToken: cancellation.Token);
        await entered.Task.WaitAsync(SignalTimeout);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    // Starts a script that waits without end on the token it finds in its context, cancels that token, which is also
    // the call's, once the script reports that it is running, and waits until the script reports that the token
    // stopped its wait. What the call throws may come from the script, so it does not leave this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task CancelCooperativeScriptAsync(ScriptEngine engine)
    {
        const string Script = """
            Log("started");
            try
            {
                await Task.Delay(-1, Cancellation);
            }
            catch (OperationCanceledException)
            {
                Log("stopped by the token");
                throw;
            }
            return 1;
            """;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var context = new OrderContext
        {
            Cancellation = cancellation.Token,
            Log = step => (step == "started" ? started : stopped).TrySetResult(),
        };

        var call = engine.RunAsync<OrderContext, int>(Script, context, cancellationToken: cancellation.Token);
        await started.Task.WaitAsync(SignalTimeout);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await stopped.Task.WaitAsync(SignalTimeout);
    }
}
