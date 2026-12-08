using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ScriptBeam.Tests.Cache;

// An in-memory distributed cache that counts reads and writes, remembers the last entry options, and can be told to
// fail or to hang. Failures are returned as faulted tasks; a hang is a task that never completes.
internal sealed class RecordingCache : IDistributedCache
{
    private readonly MemoryDistributedCache inner = new(Options.Create(new MemoryDistributedCacheOptions()));
    private int gets;
    private int sets;
    private volatile DistributedCacheEntryOptions? lastSetOptions;

    // Number of calls to Get and GetAsync.
    public int Gets => Volatile.Read(ref gets);

    // Number of calls to Set and SetAsync.
    public int Sets => Volatile.Read(ref sets);

    // The options passed to the last call to Set or SetAsync.
    public DistributedCacheEntryOptions? LastSetOptions => lastSetOptions;

    public Exception? ThrowOnGet { get; set; }

    public Exception? ThrowOnSet { get; set; }

    public bool HangOnGet { get; set; }

    public bool HangOnSet { get; set; }

    // Reads without counting.
    public byte[]? Peek(string key) => inner.Get(key);

    // Writes without counting.
    public void Seed(string key, byte[] value) => inner.Set(key, value, new DistributedCacheEntryOptions());

    public byte[]? Get(string key) => GetAsync(key).GetAwaiter().GetResult();

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        Interlocked.Increment(ref gets);
        if (ThrowOnGet is { } exception)
        {
            return Task.FromException<byte[]?>(exception);
        }

        return HangOnGet ? new TaskCompletionSource<byte[]?>().Task : inner.GetAsync(key, token);
    }

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
        SetAsync(key, value, options).GetAwaiter().GetResult();

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    {
        Interlocked.Increment(ref sets);
        lastSetOptions = options;
        if (ThrowOnSet is { } exception)
        {
            return Task.FromException(exception);
        }

        return HangOnSet ? new TaskCompletionSource().Task : inner.SetAsync(key, value, options, token);
    }

    public void Refresh(string key) => inner.Refresh(key);

    public Task RefreshAsync(string key, CancellationToken token = default) => inner.RefreshAsync(key, token);

    public void Remove(string key) => inner.Remove(key);

    public Task RemoveAsync(string key, CancellationToken token = default) => inner.RemoveAsync(key, token);
}
