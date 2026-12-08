using System.Reflection;
using Microsoft.CodeAnalysis;

namespace ScriptBeam.Internal;

/// <summary>
/// The metadata references of a compilation: the shared .NET framework, the configured assemblies, and the assemblies
/// of the context and result types and of their generic arguments.
/// </summary>
internal sealed class ReferenceSet
{
    private readonly IEnumerable<Assembly> references;

    public ReferenceSet(IEnumerable<Assembly> references)
    {
        this.references = references;
    }

    public IReadOnlyList<MetadataReference> For(Type contextType, Type resultType) => throw new NotImplementedException();
}
