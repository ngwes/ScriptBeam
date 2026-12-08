namespace ScriptBeam.Internal;

/// <summary>
/// Thrown when compiled bytes do not load as an assembly or lack the entry point they name.
/// </summary>
internal sealed class InvalidCompiledScriptException(string message, Exception? inner = null) : Exception(message, inner);
