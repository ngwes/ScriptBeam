using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ScriptBeam.Authoring;

/// <summary>
/// Turns a class declaration into what is generated for it, when the class is a script class.
/// </summary>
internal static class ScriptClassReader
{
    /// <summary>
    /// Whether a node can be the declaration of a script class, judged on syntax alone: its first base type is a generic
    /// name <c>Script</c> or <c>AsyncScript</c> with two type arguments, written plain (<c>Script&lt;C, R&gt;</c>),
    /// qualified (<c>ScriptBeam.Authoring.Script&lt;C, R&gt;</c>) or alias-qualified
    /// (<c>global::ScriptBeam.Authoring.Script&lt;C, R&gt;</c>). The symbols then confirm it.
    /// </summary>
    /// <remarks>
    /// By design, a class whose base is written through a <c>using</c> alias of the whole constructed base class
    /// (<c>using DiscountScript = Script&lt;DiscountContext, decimal&gt;;</c>), or that derives from a script class, is not
    /// a script class: its base list does not name <c>Script</c> or <c>AsyncScript</c>.
    /// </remarks>
    public static bool CanBeScriptClass(SyntaxNode node) =>
        node is ClassDeclarationSyntax { BaseList.Types: { Count: > 0 } types } &&
        types[0].Type switch
        {
            GenericNameSyntax name => IsScriptBaseName(name),
            QualifiedNameSyntax { Right: GenericNameSyntax name } => IsScriptBaseName(name),
            AliasQualifiedNameSyntax { Name: GenericNameSyntax name } => IsScriptBaseName(name),
            _ => false,
        };

    private static bool IsScriptBaseName(GenericNameSyntax name) =>
        name.Identifier.ValueText is "Script" or "AsyncScript" && name.TypeArgumentList.Arguments.Count == 2;

    /// <summary>
    /// What is generated for the class declared by the node, or <see langword="null"/> when the class is not a script
    /// class, or when another declaration of the same partial class describes it.
    /// </summary>
    public static ScriptClass? Read(GeneratorSyntaxContext syntax, CancellationToken cancellation)
    {
        var declaration = (ClassDeclarationSyntax)syntax.Node;
        if (syntax.SemanticModel.GetDeclaredSymbol(declaration, cancellation) is not { } type ||
            type.BaseType is not { } baseType ||
            !IsScriptBase(baseType.OriginalDefinition, syntax.SemanticModel.Compilation) ||
            !DescribesClass(declaration, type, cancellation))
        {
            return null;
        }

        var identifier = LocationInfo.From(declaration.Identifier.GetLocation());
        var fullName = FullName(type);

        if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword) ||
            declaration.Modifiers.Any(SyntaxKind.FileKeyword) ||
            type.ContainingType is not null ||
            type.IsGenericType)
        {
            var problem = new DiagnosticInfo(Descriptors.MustBeTopLevelPartial, identifier, Arguments(type.Name));
            return new ScriptClass(fullName, Source: null, new EquatableArray<DiagnosticInfo>(ImmutableArray.Create(problem)));
        }

        var contextType = baseType.TypeArguments[0];
        if (contextType.TypeKind == TypeKind.Error)
        {
            return null; // the compiler already reports the unknown type
        }

        var ownMembers = type.GetMembers()
            .Concat(baseType.GetMembers())
            .Where(member => !member.IsImplicitlyDeclared && member.CanBeReferencedByName)
            .ToArray();

        var problems = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var members = new List<ContextMember>();
        // The members are written for the language version of the project, read from the options of its syntax trees.
        var languageVersion = ((CSharpParseOptions)declaration.SyntaxTree.Options).LanguageVersion;
        foreach (var member in ContextMembers.Of(contextType, languageVersion, cancellation))
        {
            if (IsNameTaken(member, type, ownMembers))
            {
                if (reported.Add(member.Name))
                {
                    problems.Add(new DiagnosticInfo(Descriptors.MemberNameTaken, identifier, Arguments(member.Name, type.Name)));
                }

                continue;
            }

            members.Add(member);
        }

        return new ScriptClass(fullName, Source(type, contextType, members), new EquatableArray<DiagnosticInfo>(problems.ToImmutable()));
    }

    /// <summary>Whether a type is one of the two base classes that the generator adds to this compilation.</summary>
    private static bool IsScriptBase(INamedTypeSymbol definition, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(definition, compilation.GetTypeByMetadataName(BaseClasses.ScriptMetadataName)) ||
        SymbolEqualityComparer.Default.Equals(definition, compilation.GetTypeByMetadataName(BaseClasses.AsyncScriptMetadataName));

    /// <summary>
    /// Whether the declaration is the one that describes its class: a class split over several declarations is described
    /// once, from the first one that names a base class.
    /// </summary>
    private static bool DescribesClass(ClassDeclarationSyntax declaration, INamedTypeSymbol type, CancellationToken cancellation)
    {
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellation) is ClassDeclarationSyntax candidate && CanBeScriptClass(candidate))
            {
                return candidate.SyntaxTree == declaration.SyntaxTree && candidate.Span == declaration.Span;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the class itself already uses the name of a context member: the name of the class, or a member of the
    /// class or of its base class that a stub of that name would clash with.
    /// </summary>
    private static bool IsNameTaken(ContextMember member, INamedTypeSymbol type, ISymbol[] ownMembers) =>
        member.Name == type.Name ||
        ownMembers.Any(own =>
            own.Name == member.Name &&
            (!member.IsMethod || own is not IMethodSymbol method || ContextMembers.SignatureOf(method) == member.Signature));

    /// <summary>The name of the class with its namespaces, from which the hint name of its file is made.</summary>
    private static string FullName(INamedTypeSymbol type)
    {
        var name = new StringBuilder();
        foreach (var part in NamespacesOf(type))
        {
            name.Append(part.Name).Append('.');
        }

        return name.Append(type.Name).ToString();
    }

    private static string Source(INamedTypeSymbol type, ITypeSymbol contextType, List<ContextMember> members)
    {
        var namespaces = NamespacesOf(type);
        var indent = namespaces.Count == 0 ? "" : "    ";

        var source = new StringBuilder();
        source.Append("// <auto-generated/>\n");
        source.Append("#nullable enable\n");
        source.Append("#pragma warning disable\n");
        source.Append('\n');

        if (namespaces.Count > 0)
        {
            source.Append("namespace ").Append(string.Join(".", namespaces.Select(part => ContextMembers.Escape(part.Name)))).Append('\n');
            source.Append("{\n");
        }

        source.Append(indent).Append("// The public members of the script context, ").Append(ContextMembers.Type(contextType)).Append(",\n");
        source.Append(indent).Append("// so that the code in Run can use them by name as the script will. They are never executed.\n");
        source.Append(indent).Append("partial class ").Append(ContextMembers.Escape(type.Name)).Append('\n');
        source.Append(indent).Append("{\n");
        foreach (var line in members.SelectMany(member => member.Stub.Split('\n')))
        {
            source.Append(indent).Append("    ").Append(line).Append('\n');
        }

        source.Append(indent).Append("}\n");

        if (namespaces.Count > 0)
        {
            source.Append("}\n");
        }

        return source.ToString();
    }

    /// <summary>The namespaces that contain the type, from the outside in, without the global namespace.</summary>
    private static List<INamespaceSymbol> NamespacesOf(INamedTypeSymbol type)
    {
        var namespaces = new List<INamespaceSymbol>();
        for (var current = type.ContainingNamespace; current is { IsGlobalNamespace: false }; current = current.ContainingNamespace)
        {
            namespaces.Insert(0, current);
        }

        return namespaces;
    }

    private static EquatableArray<string> Arguments(params string[] arguments) => new(ImmutableArray.Create(arguments));
}
