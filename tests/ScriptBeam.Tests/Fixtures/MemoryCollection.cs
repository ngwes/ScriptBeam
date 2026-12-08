namespace ScriptBeam.Tests.Fixtures;

// Tests that measure loaded script code run one at a time, so that no other test loads code meanwhile.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryCollection
{
    public const string Name = "Memory";
}
