using Microsoft.Extensions.Caching.Distributed;

namespace ScriptBeam.Internal;

/// <summary>
/// Reads and writes cache entries through an <see cref="IDistributedCache"/>. A read or write that throws or exceeds
/// the timeout is reported to the error callback and treated as a failure, never as an error of the call.
/// </summary>
internal sealed class ScriptCache
{
    private readonly IDistributedCache cache;
    private readonly DistributedCacheEntryOptions? entryOptions;
    private readonly Action<Exception>? onError;
    private readonly TimeSpan timeout;

    public ScriptCache(IDistributedCache cache, DistributedCacheEntryOptions? entryOptions, Action<Exception>? onError, TimeSpan timeout)
    {
        this.cache = cache;
        this.entryOptions = entryOptions;
        this.onError = onError;
        this.timeout = timeout;
    }

    public Task<(CacheEntry? Entry, bool Failed)> TryGetAsync(string key, CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    public Task SetAsync(string key, CacheEntry entry, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
