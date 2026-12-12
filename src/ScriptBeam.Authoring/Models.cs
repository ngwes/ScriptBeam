using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ScriptBeam.Authoring;

/// <summary>
/// What the generator produces for one script class: the source of its context members and its diagnostics.
/// </summary>
/// <remarks>
/// It holds no symbols and no syntax, only values compared by content, so that an unchanged script class is not
/// generated again and no compilation is kept alive by the generator's cache.
/// </remarks>
/// <param name="FullName">The name of the class with its namespaces, from which the hint name of its file is made.</param>
/// <param name="Source">The text of the generated file, or <see langword="null"/> when nothing is generated.</param>
/// <param name="Diagnostics">The diagnostics to report.</param>
internal sealed record ScriptClass(string FullName, string? Source, EquatableArray<DiagnosticInfo> Diagnostics);

/// <summary>A diagnostic, as values that can be compared and cached.</summary>
/// <param name="Descriptor">What is reported.</param>
/// <param name="Location">Where it is reported.</param>
/// <param name="Arguments">The arguments of the message.</param>
internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo Location, EquatableArray<string> Arguments)
{
    /// <summary>The diagnostic to report.</summary>
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Location.ToLocation(), Arguments.ToArray<object>());
}

/// <summary>A location in a source file, as values that can be compared and cached.</summary>
/// <param name="FilePath">The path of the file.</param>
/// <param name="Span">The span of text.</param>
/// <param name="LineSpan">The lines and columns of the span.</param>
internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    /// <summary>The location of <paramref name="location"/>, as values.</summary>
    public static LocationInfo From(Location location) =>
        new(location.SourceTree?.FilePath ?? "", location.SourceSpan, location.GetLineSpan().Span);

    /// <summary>The location to report.</summary>
    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);
}
