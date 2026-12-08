using Microsoft.Extensions.Caching.Distributed;

namespace ScriptBeam.Internal;

/// <summary>
/// Reads and writes cache entries through an <see cref="IDistributedCache"/>. A read or write that throws or exceeds
/// the timeout is reported to the error callback and treated as a failure, never as an error of the call.
/// </summary>
internal sealed class ScriptCache
{
    private readonly IDistributedCache cache;
    private readonly DistributedCacheEntryOptions entryOptions;
    private readonly Action<Exception>? onError;
    private readonly TimeSpan timeout;

    public ScriptCache(IDistributedCache cache, DistributedCacheEntryOptions? entryOptions, Action<Exception>? onError, TimeSpan timeout)
    {
        this.cache = cache;
        this.entryOptions = entryOptions ?? new DistributedCacheEntryOptions();
        this.onError = onError;
        this.timeout = timeout;
    }

    /// <summary>
    /// Reads the entry stored under <paramref name="key"/>. A missing or unreadable entry gives no entry and no
    /// failure; a backend that throws or does not answer in time gives no entry and a failure.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller's token was cancelled.</exception>
    public async Task<(CacheEntry? Entry, bool Failed)> TryGetAsync(string key, CancellationToken cancellationToken)
    {
        byte[]? data;
        try
        {
            data = await WithinTimeoutAsync(cache.GetAsync(key, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            Report(ex);
            return (null, true);
        }

        return data is not null && CacheEntrySerializer.TryDeserialize(data, out var entry) ? (entry, false) : (null, false);
    }

    /// <summary>
    /// Writes <paramref name="entry"/> under <paramref name="key"/>. A backend that throws or does not answer in time
    /// is reported, not thrown.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller's token was cancelled.</exception>
    public async Task SetAsync(string key, CacheEntry entry, CancellationToken cancellationToken)
    {
        var data = CacheEntrySerializer.Serialize(entry);
        try
        {
            await WithinTimeoutAsync(cache.SetAsync(key, data, entryOptions, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            Report(ex);
        }
    }

    private async Task<T> WithinTimeoutAsync<T>(Task<T> operation, CancellationToken cancellationToken)
    {
        try
        {
            return await operation.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Observe(operation);
            throw;
        }
    }

    private async Task WithinTimeoutAsync(Task operation, CancellationToken cancellationToken)
    {
        try
        {
            await operation.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Observe(operation);
            throw;
        }
    }

    // An operation that is abandoned (timeout or cancellation) is left to finish; its outcome is read so that a
    // later fault is observed, and then ignored.
    private static void Observe(Task operation) =>
        operation.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private void Report(Exception exception)
    {
        try
        {
            onError?.Invoke(exception);
        }
        catch
        {
            // The callback is for observing cache failures; its own failure must not fail the call.
        }
    }
}
