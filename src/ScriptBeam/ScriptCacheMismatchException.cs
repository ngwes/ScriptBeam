namespace ScriptBeam;

/// <summary>
/// Thrown when the cache entry under the given key was compiled for other context or result types than the call asks for.
/// The script is not recompiled: use a key that identifies the types, or remove the entry.
/// </summary>
public sealed class ScriptCacheMismatchException : Exception
{
    internal ScriptCacheMismatchException(
        string cacheKey,
        string storedContextId,
        string storedResultId,
        string requestedContextId,
        string requestedResultId)
        : base($"The cache entry '{cacheKey}' was compiled for context '{storedContextId}' and result '{storedResultId}', but the call asked for context '{requestedContextId}' and result '{requestedResultId}'.")
    {
        CacheKey = cacheKey;
    }

    /// <summary>
    /// The cache key of the call.
    /// </summary>
    public string CacheKey { get; }
}
