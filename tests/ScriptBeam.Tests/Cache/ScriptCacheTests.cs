using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Internal;

namespace ScriptBeam.Tests.Cache;

public class ScriptCacheTests
{
    private const string Key = "orders/discount";

    // Bounds a call that is expected to finish, so a regression fails the test instead of hanging the run.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly RecordingCache backend = new();
    private readonly ConcurrentQueue<Exception> errors = new();

    [Fact]
    public async Task A_missing_key_is_no_entry_and_no_failure()
    {
        var (entry, failed) = await Create().TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.Null(entry);
        Assert.False(failed);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_written_entry_is_read_back()
    {
        var cache = Create();
        var written = Sample();

        await cache.SetAsync(Key, written, CancellationToken.None).WaitAsync(Guard);
        var (entry, failed) = await cache.TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.False(failed);
        Assert.NotNull(entry);
        Assert.Equal(written.ContextTypeId, entry.ContextTypeId);
        Assert.Equal(written.ResultTypeId, entry.ResultTypeId);
        Assert.Equal(written.Script.EntryTypeName, entry.Script.EntryTypeName);
        Assert.Equal(written.Script.EntryMethodName, entry.Script.EntryMethodName);
        Assert.Equal(written.Script.Assembly, entry.Script.Assembly);
        Assert.Equal(written.Script.Pdb, entry.Script.Pdb);
        Assert.Equal(1, backend.Sets);
        Assert.Equal(1, backend.Gets);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Unreadable_stored_bytes_are_no_entry_and_no_failure()
    {
        backend.Seed(Key, [1, 2, 3]);

        var (entry, failed) = await Create().TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.Null(entry);
        Assert.False(failed);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_read_that_throws_is_a_failure_reported_to_the_callback()
    {
        var down = new InvalidOperationException("down");
        backend.ThrowOnGet = down;

        var (entry, failed) = await Create().TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.Null(entry);
        Assert.True(failed);
        Assert.Same(down, Assert.Single(errors));
    }

    [Fact]
    public async Task A_write_that_throws_is_reported_to_the_callback()
    {
        var down = new InvalidOperationException("down");
        backend.ThrowOnSet = down;

        await Create().SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.Same(down, Assert.Single(errors));
    }

    [Fact]
    public async Task A_read_that_hangs_times_out_as_a_failure()
    {
        backend.HangOnGet = true;
        var cache = Create(timeout: TimeSpan.FromMilliseconds(100));

        // The backend never answers, so a read that completes was ended by the timeout. Were the timeout not applied,
        // the guard would end the wait with a TimeoutException of its own, which fails the test.
        var (entry, failed) = await cache.TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.Null(entry);
        Assert.True(failed);
        Assert.IsType<TimeoutException>(Assert.Single(errors));
    }

    [Fact]
    public async Task A_write_that_hangs_times_out_as_a_failure()
    {
        backend.HangOnSet = true;
        var cache = Create(timeout: TimeSpan.FromMilliseconds(100));

        // The backend never answers, so a write that completes was ended by the timeout. Were the timeout not applied,
        // the guard would end the wait with a TimeoutException of its own, which fails the test.
        await cache.SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.Equal(1, backend.Sets);
        Assert.IsType<TimeoutException>(Assert.Single(errors));
    }

    [Fact]
    public async Task A_read_that_fails_after_its_timeout_is_observed()
    {
        var fault = new InvalidOperationException("late");
        var unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            // The event is process-wide: count only the fault of this test.
            if (e.Exception.InnerExceptions.Any(inner => ReferenceEquals(inner, fault)))
            {
                Interlocked.Increment(ref unobserved);
            }
        };

        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            Assert.True(await FallBackThenFaultAsync(fault));
            for (var i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    [Fact]
    public async Task A_read_that_hangs_with_no_timeout_stops_when_the_caller_cancels()
    {
        backend.HangOnGet = true;
        var cache = Create(timeout: Timeout.InfiniteTimeSpan);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.TryGetAsync(Key, cancellation.Token).WaitAsync(Guard));

        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_cancellation_from_the_backend_is_a_failure_when_the_caller_did_not_cancel()
    {
        var cancelled = new OperationCanceledException();
        backend.ThrowOnGet = cancelled;

        var (entry, failed) = await Create().TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);

        Assert.Null(entry);
        Assert.True(failed);
        Assert.Same(cancelled, Assert.Single(errors));
    }

    [Fact]
    public async Task A_read_cancelled_by_the_caller_propagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        backend.ThrowOnGet = new OperationCanceledException(cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().TryGetAsync(Key, cancellation.Token).WaitAsync(Guard));

        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_write_cancelled_by_the_caller_propagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        backend.ThrowOnSet = new OperationCanceledException(cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().SetAsync(Key, Sample(), cancellation.Token).WaitAsync(Guard));

        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_failing_backend_without_a_callback_does_not_throw()
    {
        backend.ThrowOnGet = new InvalidOperationException("down");
        backend.ThrowOnSet = new InvalidOperationException("down");
        var cache = new ScriptCache(backend, null, null, DefaultTimeout);

        var (_, failed) = await cache.TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);
        await cache.SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.True(failed);
    }

    [Fact]
    public async Task A_callback_that_throws_does_not_make_the_call_throw()
    {
        backend.ThrowOnGet = new InvalidOperationException("down");
        backend.ThrowOnSet = new InvalidOperationException("down");
        var calls = 0;
        var cache = new ScriptCache(backend, null, _ =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("callback");
        }, DefaultTimeout);

        var (_, failed) = await cache.TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);
        await cache.SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.True(failed);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task The_backend_receives_the_configured_entry_options()
    {
        var options = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(10) };

        await Create(options: options).SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.Same(options, backend.LastSetOptions);
    }

    [Fact]
    public async Task The_backend_receives_default_entry_options_when_none_are_configured()
    {
        await Create().SetAsync(Key, Sample(), CancellationToken.None).WaitAsync(Guard);

        Assert.NotNull(backend.LastSetOptions);
        Assert.NotNull(backend.Peek(Key));
        Assert.Empty(errors);
    }

    // Lets a read time out, then faults the abandoned backend task. Returns whether the read fell back; every
    // reference to the backend and its task stays inside this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<bool> FallBackThenFaultAsync(Exception fault)
    {
        var backend = new LateCache();
        var cache = new ScriptCache(backend, null, null, TimeSpan.FromMilliseconds(100));
        var (_, failed) = await cache.TryGetAsync(Key, CancellationToken.None).WaitAsync(Guard);
        backend.Read.SetException(fault);
        return failed;
    }

    private ScriptCache Create(TimeSpan? timeout = null, DistributedCacheEntryOptions? options = null) =>
        new(backend, options, errors.Enqueue, timeout ?? DefaultTimeout);

    private static CacheEntry Sample() =>
        new(
            "ScriptBeam.Tests.Fixtures.OrderContext, ScriptBeam.Tests",
            "System.Decimal, System.Private.CoreLib",
            new CompiledScript([1, 2, 3, 4], [5, 6], "Submission#0", "<Factory>"));

    // A backend whose reads complete only when the test completes Read.
    private sealed class LateCache : IDistributedCache
    {
        public TaskCompletionSource<byte[]?> Read { get; } = new();

        public byte[]? Get(string key) => throw new NotSupportedException();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Read.Task;

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
            throw new NotSupportedException();

        public void Refresh(string key) => throw new NotSupportedException();

        public Task RefreshAsync(string key, CancellationToken token = default) => throw new NotSupportedException();

        public void Remove(string key) => throw new NotSupportedException();

        public Task RemoveAsync(string key, CancellationToken token = default) => throw new NotSupportedException();
    }
}
