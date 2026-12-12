using Microsoft.CodeAnalysis;

namespace ScriptBeam.Authoring;

/// <summary>The diagnostics the generator reports.</summary>
internal static class Descriptors
{
    private const string Category = "ScriptBeam.Authoring";

    /// <summary>SBA001: the script class cannot be given the members of its context.</summary>
    public static readonly DiagnosticDescriptor MustBeTopLevelPartial = new(
        "SBA001",
        "A script class must be a top-level, non-generic, partial class",
        "The script class '{0}' must be a top-level, non-generic class declared 'partial' and not 'file', so that the members of its context can be added to it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>SBA002: a context member cannot be used by name because the class already uses its name.</summary>
    public static readonly DiagnosticDescriptor MemberNameTaken = new(
        "SBA002",
        "A context member cannot be used by name in this script class",
        "The context member '{0}' cannot be used by name in the script class '{1}' because the name is taken by the class itself",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
