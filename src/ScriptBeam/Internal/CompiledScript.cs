namespace ScriptBeam.Internal;

/// <summary>
/// The output of a compilation: the assembly bytes, the portable PDB bytes when debug information was emitted,
/// and the names of the type and method that start the script.
/// </summary>
internal sealed record CompiledScript(byte[] Assembly, byte[]? Pdb, string EntryTypeName, string EntryMethodName);
