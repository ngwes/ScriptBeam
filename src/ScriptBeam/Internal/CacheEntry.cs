namespace ScriptBeam.Internal;

/// <summary>
/// What is stored in the cache: the identities of the context and result types the script was compiled for, and the compiled script.
/// </summary>
internal sealed record CacheEntry(string ContextTypeId, string ResultTypeId, CompiledScript Script);
