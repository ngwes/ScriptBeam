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

    public static Task<TResult> RunAsync<TResult>(CompiledScript script, object context, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
