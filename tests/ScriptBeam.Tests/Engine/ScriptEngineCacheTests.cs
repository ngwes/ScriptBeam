using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Internal;
using ScriptBeam.Tests.Cache;
using ScriptBeam.Tests.Fixtures;

namespace ScriptBeam.Tests.Engine;

public class ScriptEngineCacheTests
{
    private const string Doubled = "Order.Total * 2";
    private const string NotCSharp = "this is not C#";
    private const string ThrowsOnLine2 = "var a = 1;\nthrow new InvalidOperationException(\"boom\");";

    // Bounds a call that is expected to finish, so a regression fails the test instead of hanging the run.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private readonly RecordingCache cache = new();
    private readonly ConcurrentQueue<Exception> cacheErrors = new();

    private static OrderContext Ctx() => new() { Order = new Order { Total = 10m } };

    [Fact]
    public async Task Without_a_key_the_cache_is_not_touched()
    {
        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx()));

        Assert.Equal(0, cache.Gets);
        Assert.Equal(0, cache.Sets);
    }

    [Fact]
    public async Task The_first_call_with_a_key_writes_a_readable_entry()
    {
        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));

        Assert.Equal(1, cache.Gets);
        Assert.Equal(1, cache.Sets);
        Assert.True(CacheEntrySerializer.TryDeserialize(cache.Peek("k")!, out _));
    }

    [Fact]
    public async Task The_second_call_with_the_key_runs_the_stored_script_without_compiling_the_text()
    {
        var engine = Engine();
        await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>(NotCSharp, Ctx(), "k"));

        Assert.Equal(2, cache.Gets);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task An_entry_for_another_result_type_is_a_mismatch()
    {
        var engine = Engine();
        await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        var ex = await Assert.ThrowsAsync<ScriptCacheMismatchException>(() => engine.RunAsync<OrderContext, string>(Doubled, Ctx(), "k"));

        Assert.Equal("k", ex.CacheKey);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task An_entry_for_another_context_type_is_a_mismatch()
    {
        var engine = Engine();
        await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        var ex = await Assert.ThrowsAsync<ScriptCacheMismatchException>(() =>
            engine.RunAsync<Box<Order>, decimal>("Value.Total", new Box<Order> { Value = new Order { Total = 1m } }, "k"));

        Assert.Equal("k", ex.CacheKey);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task An_unreadable_entry_is_compiled_again_and_overwritten()
    {
        cache.Seed("k", [1, 2, 3]);

        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));

        Assert.True(CacheEntrySerializer.TryDeserialize(cache.Peek("k")!, out _));
    }

    [Fact]
    public async Task An_entry_whose_bytes_do_not_load_is_compiled_again_and_overwritten()
    {
        var broken = new CacheEntry(
            TypeIdentity.Of(typeof(OrderContext)),
            TypeIdentity.Of(typeof(decimal)),
            TestScripts.Compile<OrderContext, decimal>(Doubled) with { Assembly = [1, 2, 3] });
        cache.Seed("k", CacheEntrySerializer.Serialize(broken));

        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));

        Assert.Equal(1, cache.Sets);
        Assert.True(CacheEntrySerializer.TryDeserialize(cache.Peek("k")!, out var stored));
        Assert.Equal(20m, await TestScripts.RunAsync<decimal>(stored.Script, Ctx()));
    }

    [Fact]
    public async Task An_exception_thrown_by_a_stored_script_is_not_taken_for_an_unreadable_entry()
    {
        var engine = Engine();
        var thrown = new ArgumentException("no rate");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            engine.RunAsync<OrderContext, decimal>("RateFor(\"IT\")", new OrderContext { RateFor = _ => throw thrown }, "k"));
        var calls = 0;
        var context = new OrderContext
        {
            RateFor = _ =>
            {
                calls++;
                throw thrown;
            },
        };

        var caught = await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync<OrderContext, decimal>(NotCSharp, context, "k"));

        Assert.Same(thrown, caught);
        Assert.Equal(1, calls);
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task A_read_that_throws_falls_back_to_compiling_and_skips_the_write()
    {
        var failure = new InvalidOperationException("read failed");
        cache.ThrowOnGet = failure;

        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));

        Assert.Same(failure, Assert.Single(cacheErrors));
        Assert.Equal(0, cache.Sets);
    }

    [Fact]
    public async Task A_write_that_throws_is_reported_once()
    {
        var failure = new InvalidOperationException("write failed");
        cache.ThrowOnSet = failure;

        Assert.Equal(20m, await Engine().RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));

        Assert.Same(failure, Assert.Single(cacheErrors));
    }

    [Fact]
    public async Task A_read_that_hangs_times_out_and_falls_back_to_compiling()
    {
        var engine = Engine(options => options.CacheTimeout = TimeSpan.FromMilliseconds(100));
        cache.HangOnGet = true;

        // The backend never answers, so a call that completes was released by the timeout. Were the timeout not
        // applied, the guard would end the wait with a TimeoutException of its own, which fails the test.
        var result = await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k").WaitAsync(Guard);

        Assert.Equal(20m, result);
        Assert.IsType<TimeoutException>(Assert.Single(cacheErrors));
        Assert.Equal(0, cache.Sets);
    }

    [Fact]
    public async Task Without_a_cache_timeout_a_hung_read_waits_until_the_caller_cancels()
    {
        var engine = Engine(options => options.CacheTimeout = Timeout.InfiniteTimeSpan);

        // Compiles once without the cache, so that a call that falls back to compiling would end well within the wait below.
        await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx());
        cache.HangOnGet = true;
        using var cancellation = new CancellationTokenSource();

        var call = engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k", cancellation.Token);

        // The default timeout is one second: a call still running five seconds later proves the option is used. A slow
        // runner can only make the call look slower, never complete it: this wait cannot fail because of speed.
        await Assert.ThrowsAsync<TimeoutException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Guard));
        Assert.Empty(cacheErrors);
        Assert.Equal(0, cache.Sets);
    }

    [Fact]
    public async Task A_failing_backend_without_an_error_callback_does_not_fail_the_call()
    {
        cache.ThrowOnGet = new InvalidOperationException("read failed");
        var engine = new ScriptEngine(new ScriptEngineOptions { Cache = cache });

        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));
    }

    [Fact]
    public async Task Writes_use_the_configured_entry_options()
    {
        var entryOptions = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(5) };

        await Engine(options => options.CacheEntryOptions = entryOptions).RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        Assert.Equal(TimeSpan.FromMinutes(5), cache.LastSetOptions?.SlidingExpiration);
    }

    [Fact]
    public async Task Stack_traces_of_a_stored_script_show_script_lines_with_debug_information()
    {
        var engine = Engine(options => options.EmitDebugInformation = true);
        await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(ThrowsOnLine2, Ctx(), "k"));

        var info = await Thrown.CaptureAsync(() => engine.RunAsync<OrderContext, int>(ThrowsOnLine2, Ctx(), "k"));

        Assert.Equal(1, cache.Sets);
        Assert.Contains("script.csx:line 2", info.StackTrace, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task An_entry_runs_whatever_the_debug_setting_of_the_reading_engine(bool writerDebug, bool readerDebug)
    {
        var writer = Engine(options => options.EmitDebugInformation = writerDebug);
        var reader = Engine(options => options.EmitDebugInformation = readerDebug);
        await writer.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        Assert.Equal(20m, await reader.RunAsync<OrderContext, decimal>(NotCSharp, Ctx(), "k"));
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task Non_ascii_text_survives_the_cache()
    {
        var engine = Engine(options => options.EmitDebugInformation = true);

        Assert.Equal("héllo ✓", await engine.RunAsync<OrderContext, string>("\"héllo ✓\"", Ctx(), "k"));
        Assert.Equal("héllo ✓", await engine.RunAsync<OrderContext, string>("\"héllo ✓\"", Ctx(), "k"));
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task A_generic_context_is_stored_and_run_again()
    {
        var engine = Engine();
        var context = new Box<Order> { Value = new Order { Total = 3m } };

        Assert.Equal(3m, await engine.RunAsync<Box<Order>, decimal>("Value.Total", context, "k"));
        Assert.Equal(3m, await engine.RunAsync<Box<Order>, decimal>("Value.Total", context, "k"));
        Assert.Equal(1, cache.Sets);
    }

    [Fact]
    public async Task Concurrent_calls_on_a_cold_key_all_succeed()
    {
        var engine = Engine();

        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(i =>
            Task.Run(() => engine.RunAsync<OrderContext, decimal>(Doubled, new OrderContext { Order = new Order { Total = i } }, "k"))));

        Assert.Equal(Enumerable.Range(0, 32).Select(i => i * 2m), results);
        Assert.True(CacheEntrySerializer.TryDeserialize(cache.Peek("k")!, out _));
        var sets = cache.Sets;
        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));
        Assert.Equal(sets, cache.Sets);
        Assert.Empty(cacheErrors);
    }

    public static TheoryData<TimeSpan, bool> TimeoutsOutOfRange => new()
    {
        { TimeSpan.MaxValue, true },
        { TimeSpan.MaxValue, false },
        { TimeSpan.FromMilliseconds(-2), true },
        { TimeSpan.FromMilliseconds(-2), false },
        { TimeSpan.MinValue, true },
        { TimeSpan.Zero, true },
        { TimeSpan.Zero, false },
        { LargestCacheTimeout + TimeSpan.FromMilliseconds(1), true },
    };

    [Theory]
    [MemberData(nameof(TimeoutsOutOfRange))]
    public void A_cache_timeout_out_of_range_is_rejected_by_the_constructor(TimeSpan timeout, bool withCache)
    {
        var options = new ScriptEngineOptions { Cache = withCache ? cache : null, CacheTimeout = timeout };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptEngine(options));

        Assert.Equal("options", ex.ParamName);
        Assert.Contains("CacheTimeout", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Timeout.InfiniteTimeSpan", ex.Message, StringComparison.Ordinal);
    }

    public static TheoryData<TimeSpan> TimeoutsInRange => new()
    {
        Timeout.InfiniteTimeSpan,
        TimeSpan.FromMilliseconds(1),
        LargestCacheTimeout,
    };

    // The engine writes and reads with the timeout, so a value the runtime rejected would show as cache errors.
    [Theory]
    [MemberData(nameof(TimeoutsInRange))]
    public async Task A_cache_timeout_in_range_is_accepted_and_used(TimeSpan timeout)
    {
        var engine = Engine(options => options.CacheTimeout = timeout);

        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k"));
        Assert.Equal(20m, await engine.RunAsync<OrderContext, decimal>(NotCSharp, Ctx(), "k"));

        Assert.Empty(cacheErrors);
        Assert.Equal(1, cache.Sets);
    }

    // The largest timeout that Task.WaitAsync accepts.
    private static TimeSpan LargestCacheTimeout => TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    [Fact]
    public async Task Changing_the_entry_options_after_construction_does_not_change_the_writes()
    {
        var absolute = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var entryOptions = new DistributedCacheEntryOptions
        {
            AbsoluteExpiration = absolute,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1),
            SlidingExpiration = TimeSpan.FromMinutes(5),
        };
        var engine = Engine(options => options.CacheEntryOptions = entryOptions);

        entryOptions.AbsoluteExpiration = null;
        entryOptions.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
        entryOptions.SlidingExpiration = null;
        await engine.RunAsync<OrderContext, decimal>(Doubled, Ctx(), "k");

        var written = cache.LastSetOptions!;
        Assert.Equal(absolute, written.AbsoluteExpiration);
        Assert.Equal(TimeSpan.FromDays(1), written.AbsoluteExpirationRelativeToNow);
        Assert.Equal(TimeSpan.FromMinutes(5), written.SlidingExpiration);
    }

    private ScriptEngine Engine(Action<ScriptEngineOptions>? configure = null)
    {
        var options = new ScriptEngineOptions { Cache = cache, OnCacheError = cacheErrors.Enqueue };
        configure?.Invoke(options);
        return new ScriptEngine(options);
    }
}
