namespace ScriptBeam.Internal;

/// <summary>
/// Compiles script text into a <see cref="CompiledScript"/>.
/// </summary>
internal sealed class ScriptCompiler
{
    /// <summary>
    /// The start of the name of every compiled script assembly.
    /// </summary>
    public const string AssemblyNamePrefix = "script_";

    private readonly ReferenceSet references;
    private readonly IEnumerable<string> imports;
    private readonly bool emitDebugInformation;

    public ScriptCompiler(ReferenceSet references, IEnumerable<string> imports, bool emitDebugInformation)
    {
        this.references = references;
        this.imports = imports;
        this.emitDebugInformation = emitDebugInformation;
    }

    public CompiledScript Compile(string code, Type contextType, Type resultType, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
