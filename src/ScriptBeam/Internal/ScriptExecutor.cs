using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace ScriptBeam.Internal;

/// <summary>
/// Loads a compiled script into its own collectible load context, runs it with the context object, and unloads the
/// load context when the script's task completes.
/// </summary>
internal static class ScriptExecutor
{
    /// <summary>
    /// The name of the collectible load context of every script run.
    /// </summary>
    public const string ContextName = "ScriptBeam.Script";

    /// <summary>
    /// Runs <paramref name="script"/> with <paramref name="context"/> and returns its result. Anything the script throws
    /// reaches the caller unchanged. When <paramref name="cancellationToken"/> is cancelled while the script runs, the
    /// call stops waiting; the script keeps running and its code is unloaded once it ends. A script that has not
    /// started when the token is cancelled never starts.
    /// </summary>
    /// <exception cref="InvalidCompiledScriptException">
    /// The bytes do not load as an assembly, or the entry point is missing or does not return <typeparamref name="TResult"/>.
    /// </exception>
    public static async Task<TResult> RunAsync<TResult>(CompiledScript script, object context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var loadContext = new AssemblyLoadContext(ContextName, isCollectible: true);
        Task<TResult>? task = null;
        try
        {
            task = Start<TResult>(loadContext, script, context, cancellationToken);
            return await (cancellationToken.CanBeCanceled ? task.WaitAsync(cancellationToken) : task).ConfigureAwait(false);
        }
        finally
        {
            if (task is null || task.IsCompleted)
            {
                // The task may have faulted after a cancelled wait stopped watching it: observe the fault here too.
                _ = task?.Exception;
                loadContext.Unload();
            }
            else
            {
                UnloadWhenCompleted(task, loadContext);
            }
        }
    }

    // Loads the script and starts it. Kept out of the state machine of RunAsync, so that the assembly, the method and
    // the delegate are referenced only from this frame and from the started task.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<TResult> Start<TResult>(AssemblyLoadContext loadContext, CompiledScript script, object context, CancellationToken cancellationToken)
    {
        var entry = Load<TResult>(loadContext, script);
        if (cancellationToken.CanBeCanceled)
        {
            // With the token, a script that has not started when the token is cancelled never starts: the task is
            // cancelled instead, and the load context is unloaded with it.
            return Task.Run(() => entry([context, null!]), cancellationToken);
        }

        // Compiled script code does not use ConfigureAwait(false), so its awaits capture the caller's synchronization
        // context, or else the caller's task scheduler: a caller blocking on the result would deadlock, and a context
        // or scheduler that stops running queued work would leave the script unfinished and its code loaded. So the
        // entry runs with no synchronization context, inside a task run inline on the default scheduler: the script
        // starts on the caller's thread and its awaits capture neither the caller's context nor its scheduler. (When
        // the caller's stack is nearly exhausted, the runtime runs that task on the thread pool instead, and this
        // thread waits until the entry returns.) A synchronous throw from the entry reaches the caller unwrapped. Like
        // Task.Run, the task accepts no attached children; nothing references it once this method returns.
        var callerContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var start = new Task<Task<TResult>>(() => entry([context, null!]), TaskCreationOptions.DenyChildAttach);
            start.RunSynchronously(TaskScheduler.Default);
            return start.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(callerContext);
        }
    }

    private static Func<object[], Task<TResult>> Load<TResult>(AssemblyLoadContext loadContext, CompiledScript script)
    {
        try
        {
            using var pe = new MemoryStream(script.Assembly, writable: false);
            using var pdb = script.Pdb is null ? null : new MemoryStream(script.Pdb, writable: false);
            var assembly = loadContext.LoadFromStream(pe, pdb);
            var type = assembly.GetType(script.EntryTypeName, throwOnError: false)
                ?? throw new InvalidCompiledScriptException($"The compiled script has no entry type '{script.EntryTypeName}'.");
            var method = type.GetMethod(script.EntryMethodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new InvalidCompiledScriptException($"The compiled script has no entry method '{script.EntryMethodName}'.");
            return method.CreateDelegate<Func<object[], Task<TResult>>>();
        }
        catch (Exception exception) when (exception is BadImageFormatException or FileLoadException or TypeLoadException or ArgumentException)
        {
            throw new InvalidCompiledScriptException($"The compiled script cannot be run: {exception.Message}", exception);
        }
    }

    // Unloads once an abandoned script ends, and observes its exception so that a late fault is not reported as unobserved.
    private static void UnloadWhenCompleted(Task task, AssemblyLoadContext loadContext) =>
        task.ContinueWith(
            static (completed, state) =>
            {
                _ = completed.Exception;
                ((AssemblyLoadContext)state!).Unload();
            },
            loadContext,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
}
