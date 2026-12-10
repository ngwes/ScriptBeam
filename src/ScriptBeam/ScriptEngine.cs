using Microsoft.Extensions.Caching.Distributed;
using ScriptBeam.Internal;

namespace ScriptBeam;

/// <summary>
/// Runs C# script text against a context object. Every call loads the compiled script into its own collectible
/// load context and unloads it when the script ends, so the compiled code can always be released.
/// </summary>
/// <remarks>
/// An engine is safe to use from many threads and is meant to live as long as the application.
/// </remarks>
public sealed class ScriptEngine
{
    // The largest timeout Task.WaitAsync accepts.
    private static readonly TimeSpan MaxCacheTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly ScriptCompiler compiler;
    private readonly ScriptCache? cache;

    /// <summary>
    /// Creates an engine. The options are read now; later changes to them have no effect on this engine.
    /// </summary>
    /// <param name="options">The settings of the engine, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="ScriptEngineOptions.CacheTimeout"/> is neither <see cref="Timeout.InfiniteTimeSpan"/> nor greater
    /// than zero and at most 4,294,967,294 milliseconds.
    /// </exception>
    public ScriptEngine(ScriptEngineOptions? options = null)
    {
        options ??= new ScriptEngineOptions();
        var timeout = options.CacheTimeout;
        if (timeout != Timeout.InfiniteTimeSpan && (timeout <= TimeSpan.Zero || timeout > MaxCacheTimeout))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                timeout,
                $"ScriptEngineOptions.CacheTimeout must be Timeout.InfiniteTimeSpan, or greater than zero and at most {MaxCacheTimeout.TotalMilliseconds:F0} milliseconds ({MaxCacheTimeout}).");
        }

        var references = options.References.ToArray();
        var imports = options.Imports.ToArray();

        compiler = new ScriptCompiler(new ReferenceSet(references), imports, options.EmitDebugInformation);
        cache = options.Cache is null
            ? null
            : new ScriptCache(options.Cache, Copy(options.CacheEntryOptions), options.OnCacheError, timeout);
    }

    /// <summary>
    /// Compiles and runs a script, or runs the compiled script stored in the cache under <paramref name="cacheKey"/>.
    /// The script sees the public members of <paramref name="context"/> by name.
    /// </summary>
    /// <typeparam name="TContext">The type of the context object. It must be visible outside its assembly.</typeparam>
    /// <typeparam name="TResult">The type of the result. It must be visible outside its assembly.</typeparam>
    /// <param name="code">
    /// The text of the script: an expression, statements with <c>return</c>, or statements followed by a final expression
    /// without a semicolon, whose value is the result; it may use <c>await</c>.
    /// </param>
    /// <param name="context">The object whose public members the script uses.</param>
    /// <param name="cacheKey">
    /// The key under which the compiled script is read from and written to <see cref="ScriptEngineOptions.Cache"/>,
    /// or <see langword="null"/> to compile without touching the cache. When an entry exists, the text is neither compiled nor compared.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the wait for the script. A script that has started is not stopped: it runs until it ends by itself. A
    /// script that has not started yet when the token is cancelled does not start.
    /// </param>
    /// <returns>The value the script returns, or <c>default(TResult)</c> when it returns nothing.</returns>
    /// <remarks>
    /// Argument and usage errors (<see cref="ArgumentNullException"/>, <see cref="ArgumentException"/> and
    /// <see cref="InvalidOperationException"/>) are thrown by the call itself, before a task is returned. Every other
    /// error comes through the returned task: <see cref="ScriptCompilationException"/>,
    /// <see cref="ScriptCacheMismatchException"/>, <see cref="NotSupportedException"/> for a context or result type
    /// whose assembly has no file, <see cref="OperationCanceledException"/>, and whatever the script or a delegate of
    /// the context throws, unchanged.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="code"/> or <paramref name="context"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="code"/> is empty or white space, <paramref name="cacheKey"/> is empty,
    /// or <typeparamref name="TContext"/> or <typeparamref name="TResult"/> is not visible outside its assembly.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="cacheKey"/> is given and no cache is configured.</exception>
    /// <exception cref="NotSupportedException">
    /// The assembly of the context or result type has no file on disk, and the call has to compile. A call that runs a
    /// stored entry compiles nothing and does not check.
    /// </exception>
    /// <exception cref="ScriptCompilationException">The script does not compile.</exception>
    /// <exception cref="ScriptCacheMismatchException">The cache entry was compiled for other context or result types.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public Task<TResult> RunAsync<TContext, TResult>(
        string code,
        TContext context,
        string? cacheKey = null,
        CancellationToken cancellationToken = default)
        where TContext : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(context);
        if (cacheKey is not null)
        {
            ArgumentException.ThrowIfNullOrEmpty(cacheKey);
            if (cache is null)
            {
                throw new InvalidOperationException(
                    "A cache key was given, but the engine has no cache. Set ScriptEngineOptions.Cache, or call without a cache key.");
            }
        }

        EnsureVisible(typeof(TContext), nameof(TContext));
        EnsureVisible(typeof(TResult), nameof(TResult));

        return RunCoreAsync<TResult>(code, context, typeof(TContext), cacheKey, cancellationToken);
    }

    // The compiled script and the cache entry live only in the locals of this call: the engine keeps nothing of a
    // script between calls.
    private async Task<TResult> RunCoreAsync<TResult>(
        string code,
        object context,
        Type contextType,
        string? cacheKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var resultType = typeof(TResult);
        if (cacheKey is null)
        {
            var script = compiler.Compile(code, contextType, resultType, cancellationToken);
            return await ScriptExecutor.RunAsync<TResult>(script, context, cancellationToken).ConfigureAwait(false);
        }

        var contextId = TypeIdentity.Of(contextType);
        var resultId = TypeIdentity.Of(resultType);

        var (stored, readFailed) = await cache!.TryGetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
        if (stored is not null)
        {
            // The stored script is run as it is: the text of this call is neither compiled nor compared.
            if (stored.ContextTypeId != contextId || stored.ResultTypeId != resultId)
            {
                throw new ScriptCacheMismatchException(cacheKey, stored.ContextTypeId, stored.ResultTypeId, contextId, resultId);
            }

            try
            {
                return await ScriptExecutor.RunAsync<TResult>(stored.Script, context, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidCompiledScriptException)
            {
                // The stored bytes do not load or lack their entry point: the entry is unreadable, so it is replaced.
            }
        }

        var entry = new CacheEntry(contextId, resultId, compiler.Compile(code, contextType, resultType, cancellationToken));

        // A failed read is not followed by a write in the same call. A read that returned an entry did not fail.
        if (!readFailed)
        {
            await cache.SetAsync(cacheKey, entry, cancellationToken).ConfigureAwait(false);
        }

        return await ScriptExecutor.RunAsync<TResult>(entry.Script, context, cancellationToken).ConfigureAwait(false);
    }

    // A copy, so that later changes to the caller's object do not reach this engine's writes.
    private static DistributedCacheEntryOptions? Copy(DistributedCacheEntryOptions? options) =>
        options is null
            ? null
            : new DistributedCacheEntryOptions
            {
                AbsoluteExpiration = options.AbsoluteExpiration,
                AbsoluteExpirationRelativeToNow = options.AbsoluteExpirationRelativeToNow,
                SlidingExpiration = options.SlidingExpiration,
            };

    private static void EnsureVisible(Type type, string typeParameterName)
    {
        if (!type.IsVisible)
        {
            throw new ArgumentException(
                $"The type '{type}' is not visible outside its assembly, so scripts cannot use it. Make it and the types it is built from public.",
                typeParameterName);
        }
    }
}
