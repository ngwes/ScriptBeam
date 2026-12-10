using System.Reflection;
using Microsoft.Extensions.Caching.Distributed;

namespace ScriptBeam;

/// <summary>
/// Settings of a <see cref="ScriptEngine"/>. They are read when the engine is constructed; later changes have no effect on it.
/// </summary>
public sealed class ScriptEngineOptions
{
    /// <summary>
    /// Assemblies that scripts can use, in addition to the shared .NET framework and the assemblies of the context and result types.
    /// Starts empty.
    /// </summary>
    public IList<Assembly> References { get; } = new List<Assembly>();

    /// <summary>
    /// Namespaces imported into every script, as if by <c>using</c> directives.
    /// Starts with <c>System</c>, <c>System.Collections.Generic</c>, <c>System.Linq</c> and <c>System.Threading.Tasks</c>.
    /// </summary>
    public IList<string> Imports { get; } = new List<string>
    {
        "System",
        "System.Collections.Generic",
        "System.Linq",
        "System.Threading.Tasks",
    };

    /// <summary>
    /// The distributed cache that stores compiled scripts under the key passed to
    /// <see cref="ScriptEngine.RunAsync{TContext, TResult}(string, TContext, string?, CancellationToken)"/>.
    /// <see langword="null"/> by default: no cache, and passing a key is an error.
    /// </summary>
    public IDistributedCache? Cache { get; set; }

    /// <summary>
    /// Options, such as the expiry, used when a compiled script is written to <see cref="Cache"/>.
    /// <see langword="null"/> by default.
    /// </summary>
    public DistributedCacheEntryOptions? CacheEntryOptions { get; set; }

    /// <summary>
    /// When <see langword="true"/>, scripts are compiled with a portable PDB, so stack traces show <c>script.csx:line N</c>.
    /// <see langword="false"/> by default.
    /// </summary>
    public bool EmitDebugInformation { get; set; }

    /// <summary>
    /// Receives the exception of a cache read or write that failed or timed out. The call then compiles the script and succeeds.
    /// <see langword="null"/> by default: such exceptions are dropped.
    /// </summary>
    public Action<Exception>? OnCacheError { get; set; }

    /// <summary>
    /// How long a cache read or write may take before it counts as failed.
    /// One second by default; <see cref="Timeout.InfiniteTimeSpan"/> waits without limit.
    /// </summary>
    /// <remarks>
    /// The value must be <see cref="Timeout.InfiniteTimeSpan"/>, or greater than zero and at most 4,294,967,294
    /// milliseconds (about 49.7 days); otherwise the <see cref="ScriptEngine"/> constructor throws
    /// <see cref="ArgumentOutOfRangeException"/>, whether or not <see cref="Cache"/> is set.
    /// </remarks>
    public TimeSpan CacheTimeout { get; set; } = TimeSpan.FromSeconds(1);
}
