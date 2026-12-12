using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring;

/// <summary>
/// The members a script uses by name, and the private stub that stands for each of them in a script class.
/// </summary>
internal static class ContextMembers
{
    /// <summary>Types written fully qualified with <c>global::</c>, keywords for special types, nullable annotations kept.</summary>
    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// The public members of <paramref name="contextType"/> and of its base types (of its base interfaces when it is an
    /// interface) that can be used by name, each with its stub. A member hidden by a member of a more derived type is left out.
    /// </summary>
    public static IEnumerable<ContextMember> Of(ITypeSymbol contextType, CancellationToken cancellation)
    {
        var nonMethodNames = new HashSet<string>(StringComparer.Ordinal);
        var methodNames = new HashSet<string>(StringComparer.Ordinal);
        var methodSignatures = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in TypesSeenBy(contextType))
        {
            foreach (var symbol in type.GetMembers())
            {
                cancellation.ThrowIfCancellationRequested();
                if (!CanBeUsedByName(symbol) || Create(symbol) is not { } member)
                {
                    continue;
                }

                if (member.IsMethod)
                {
                    if (nonMethodNames.Contains(member.Name) || !methodSignatures.Add(member.Signature))
                    {
                        continue;
                    }

                    methodNames.Add(member.Name);
                }
                else if (methodNames.Contains(member.Name) || !nonMethodNames.Add(member.Name))
                {
                    continue;
                }

                yield return member;
            }
        }
    }

    /// <summary>The signature by which C# tells overloads apart: name, number of type parameters, parameter types.</summary>
    public static string SignatureOf(IMethodSymbol method)
    {
        var signature = new StringBuilder(method.Name).Append('`').Append(method.Arity).Append('(');
        foreach (var parameter in method.Parameters)
        {
            if (parameter.Ordinal > 0)
            {
                signature.Append(',');
            }

            // ref, out and in cannot tell overloads apart, but any of them against none can.
            signature.Append(parameter.RefKind == RefKind.None ? "" : "&").Append(Signature(parameter.Type));
        }

        return signature.Append(')').ToString();
    }

    /// <summary>A name written so that it is never read as a keyword.</summary>
    public static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;

    /// <summary>A type as it is written in generated code.</summary>
    public static string Type(ITypeSymbol type) => type.ToDisplayString(TypeFormat);

    private static IEnumerable<ITypeSymbol> TypesSeenBy(ITypeSymbol contextType)
    {
        for (var current = contextType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            yield return current;
        }

        if (contextType.TypeKind == TypeKind.Interface)
        {
            foreach (var baseInterface in contextType.AllInterfaces)
            {
                yield return baseInterface;
            }
        }
    }

    private static bool CanBeUsedByName(ISymbol member) =>
        member.DeclaredAccessibility == Accessibility.Public &&
        !member.IsImplicitlyDeclared &&
        !member.IsOverride &&
        member.CanBeReferencedByName &&
        // A static abstract or virtual member of an interface is reached through a type parameter, never by name.
        !(member.IsStatic && (member.IsAbstract || member.IsVirtual));

    private static ContextMember? Create(ISymbol member) => member switch
    {
        IPropertySymbol { IsIndexer: false } property => Property(property),
        IFieldSymbol field => Field(field),
        IMethodSymbol { MethodKind: MethodKind.Ordinary, IsVararg: false } method => Method(method),
        _ => null,
    };

    private static ContextMember? Property(IPropertySymbol property)
    {
        var byReference = property.ReturnsByRefReadonly ? "ref readonly " : property.ReturnsByRef ? "ref " : "";
        var get = property.GetMethod is { DeclaredAccessibility: Accessibility.Public };
        var set = byReference.Length == 0 && property.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false };
        if (!get && !set)
        {
            return null;
        }

        var text = $"{Modifiers(property)}{byReference}{Type(property.Type)} {Escape(property.Name)} {{ {Accessors(get, set)} }}";
        return new ContextMember(property.Name, property.Name, IsMethod: false, text, DocumentationReference(property));
    }

    private static ContextMember Field(IFieldSymbol field)
    {
        var set = !field.IsReadOnly && !field.IsConst;
        var text = $"{Modifiers(field)}{Type(field.Type)} {Escape(field.Name)} {{ {Accessors(get: true, set)} }}";
        return new ContextMember(field.Name, field.Name, IsMethod: false, text, DocumentationReference(field));
    }

    private static ContextMember Method(IMethodSymbol method)
    {
        var text = new StringBuilder(Modifiers(method));
        if (method.ReturnsVoid)
        {
            text.Append("void");
        }
        else
        {
            text.Append(method.ReturnsByRefReadonly ? "ref readonly " : method.ReturnsByRef ? "ref " : "").Append(Type(method.ReturnType));
        }

        text.Append(' ').Append(Escape(method.Name));
        if (method.TypeParameters.Length > 0)
        {
            text.Append('<').Append(string.Join(", ", method.TypeParameters.Select(parameter => Escape(parameter.Name)))).Append('>');
        }

        text.Append('(').Append(string.Join(", ", method.Parameters.Select(Parameter))).Append(')');
        foreach (var parameter in method.TypeParameters)
        {
            var constraints = Constraints(parameter);
            if (constraints.Count > 0)
            {
                text.Append(" where ").Append(Escape(parameter.Name)).Append(" : ").Append(string.Join(", ", constraints));
            }
        }

        text.Append(" => throw null!;");
        return new ContextMember(method.Name, SignatureOf(method), IsMethod: true, text.ToString(), DocumentationReference: null);
    }

    private static string Parameter(IParameterSymbol parameter)
    {
        var text = new StringBuilder();
        // An out parameter and a params parameter are scoped without saying so.
        if (parameter.IsParams)
        {
            text.Append("params ");
        }
        else if (parameter.ScopedKind != ScopedKind.None && parameter.RefKind != RefKind.Out)
        {
            text.Append("scoped ");
        }

        text.Append(parameter.RefKind switch
        {
            RefKind.Ref => "ref ",
            RefKind.Out => "out ",
            RefKind.In => "in ",
            RefKind.RefReadOnlyParameter => "ref readonly ",
            _ => "",
        });

        text.Append(Type(parameter.Type)).Append(' ').Append(Escape(parameter.Name));
        if (parameter.HasExplicitDefaultValue)
        {
            text.Append(" = ").Append(DefaultValue(parameter.Type, parameter.ExplicitDefaultValue));
        }
        else if (parameter.IsOptional && !parameter.IsParams)
        {
            text.Append(" = default");
        }

        return text.ToString();
    }

    /// <summary>A default value written as a constant of the type of its parameter.</summary>
    private static string DefaultValue(ITypeSymbol type, object? value)
    {
        if (value is null)
        {
            return "default";
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            return $"({Type(type)})({Literal(value)})";
        }

        return Literal(value);
    }

    private static string Literal(object value) => value switch
    {
        string text => SymbolDisplay.FormatLiteral(text, quote: true),
        char character => SymbolDisplay.FormatLiteral(character, quote: true),
        bool boolean => boolean ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture) + "m",
        float number when float.IsNaN(number) => "float.NaN",
        float number when float.IsPositiveInfinity(number) => "float.PositiveInfinity",
        float number when float.IsNegativeInfinity(number) => "float.NegativeInfinity",
        float number => number.ToString("R", CultureInfo.InvariantCulture) + "f",
        double number when double.IsNaN(number) => "double.NaN",
        double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
        double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
        double number => number.ToString("R", CultureInfo.InvariantCulture) + "d",
        long number => number.ToString(CultureInfo.InvariantCulture) + "L",
        ulong number => number.ToString(CultureInfo.InvariantCulture) + "UL",
        uint number => number.ToString(CultureInfo.InvariantCulture) + "U",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => "default",
    };

    private static List<string> Constraints(ITypeParameterSymbol parameter)
    {
        var constraints = new List<string>();
        if (parameter.HasReferenceTypeConstraint)
        {
            constraints.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
        }
        else if (parameter.HasUnmanagedTypeConstraint)
        {
            constraints.Add("unmanaged");
        }
        else if (parameter.HasValueTypeConstraint)
        {
            constraints.Add("struct");
        }
        else if (parameter.HasNotNullConstraint)
        {
            constraints.Add("notnull");
        }

        constraints.AddRange(parameter.ConstraintTypes.Select(Type));
        if (parameter.HasConstructorConstraint && !parameter.HasValueTypeConstraint)
        {
            constraints.Add("new()");
        }

        return constraints;
    }

    private static string Modifiers(ISymbol member) => member.IsStatic ? "private static " : "private ";

    private static string Accessors(bool get, bool set) =>
        (get ? "get => throw null!;" : "") + (get && set ? " " : "") + (set ? "set { }" : "");

    /// <summary>What a documentation comment can point at to show the documentation of the context member.</summary>
    private static string? DocumentationReference(ISymbol member) =>
        member.ContainingType.IsGenericType
            ? null
            : member.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + Escape(member.Name);

    private static string Signature(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter => "!!" + parameter.Ordinal,
        _ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
    };
}

/// <summary>A context member and the private stub that stands for it in a script class.</summary>
/// <param name="Name">The name of the member.</param>
/// <param name="Signature">What tells it apart from members of the same name: the name, or for a method its signature.</param>
/// <param name="IsMethod">Whether it is a method.</param>
/// <param name="Stub">The declaration of the stub.</param>
/// <param name="DocumentationReference">The <c>cref</c> of the member, when one can be written.</param>
internal sealed record ContextMember(string Name, string Signature, bool IsMethod, string Stub, string? DocumentationReference);
