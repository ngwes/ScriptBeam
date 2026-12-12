using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ScriptBeam.Authoring;

/// <summary>
/// The members a script uses by name, and the private stub that stands for each of them in a script class.
/// </summary>
/// <remarks>
/// <para>
/// A property becomes a property, a field a field, a constant a constant, an event an event with empty accessors, and
/// an ordinary method a method with the same signature, so that each binds in <c>Run</c> as the member binds in a
/// script. The attributes that change how a use of the member compiles (nullable analysis, <c>Obsolete</c>,
/// <c>Conditional</c>, overload priority, interpolated string handler arguments) are copied.
/// </para>
/// <para>
/// Left out: members that are not public, indexers, operators, conversions, constructors, overrides of the members of
/// <see cref="object"/>, static abstract and static virtual interface members, and members whose signature uses a
/// pointer, a type that cannot be resolved, or a type that is obsolete as an error.
/// </para>
/// </remarks>
internal static class ContextMembers
{
    /// <summary>Types written fully qualified with <c>global::</c>, keywords for special types, nullable annotations kept.</summary>
    private static readonly SymbolDisplayFormat AnnotatedFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>Types written fully qualified, for members compiled without nullable annotations.</summary>
    private static readonly SymbolDisplayFormat ObliviousFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    /// <summary>
    /// The attributes of nullable analysis. C# reads them from the member as declared in the type of the receiver, so
    /// they are copied from the most derived override.
    /// </summary>
    private static readonly HashSet<string> FlowAttributes = new(StringComparer.Ordinal)
    {
        "System.Diagnostics.CodeAnalysis.AllowNullAttribute",
        "System.Diagnostics.CodeAnalysis.DisallowNullAttribute",
        "System.Diagnostics.CodeAnalysis.MaybeNullAttribute",
        "System.Diagnostics.CodeAnalysis.NotNullAttribute",
        "System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute",
        "System.Diagnostics.CodeAnalysis.NotNullWhenAttribute",
        "System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute",
        "System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute",
        "System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute",
        "System.Diagnostics.CodeAnalysis.MemberNotNullAttribute",
        "System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute",
    };

    /// <summary>
    /// The attributes that change how a call binds. C# binds a call to the member that an override overrides, so they
    /// are copied from the member at the root of the chain of overrides.
    /// </summary>
    private static readonly HashSet<string> BindingAttributes = new(StringComparer.Ordinal)
    {
        "System.ObsoleteAttribute",
        "System.Diagnostics.ConditionalAttribute",
        "System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute",
        "System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute",
    };

    /// <summary>
    /// The public members of <paramref name="contextType"/> and of its base types (of its base interfaces when it is an
    /// interface) that can be used by name, each with its stub. A member hidden by a member of a more derived type,
    /// or overridden by one, is left out.
    /// </summary>
    public static IEnumerable<ContextMember> Of(ITypeSymbol contextType, LanguageVersion languageVersion, CancellationToken cancellation)
    {
        var nonMethodNames = new HashSet<string>(StringComparer.Ordinal);
        var methodNames = new HashSet<string>(StringComparer.Ordinal);
        var methodSignatures = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in TypesSeenBy(contextType))
        {
            foreach (var symbol in type.GetMembers())
            {
                cancellation.ThrowIfCancellationRequested();
                if (!CanBeUsedByName(symbol))
                {
                    continue;
                }

                // A member that hides or overrides others hides them even when it cannot be written itself.
                if (symbol is IMethodSymbol method)
                {
                    if (nonMethodNames.Contains(symbol.Name) || !methodSignatures.Add(SignatureOf(method)))
                    {
                        continue;
                    }

                    methodNames.Add(symbol.Name);
                }
                else if (methodNames.Contains(symbol.Name) || !nonMethodNames.Add(symbol.Name))
                {
                    continue;
                }

                if (Create(symbol, languageVersion) is { } member)
                {
                    yield return member;
                }
            }
        }
    }

    /// <summary>
    /// The signature by which C# tells overloads apart: name, number of type parameters, parameter types. Tuple element
    /// names, <c>dynamic</c> against <c>object</c> and nullable annotations do not count, as for C#.
    /// </summary>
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
            signature.Append(parameter.RefKind == RefKind.None ? "" : "&").Append(Erased(parameter.Type));
        }

        return signature.Append(')').ToString();
    }

    /// <summary>A name written so that it is never read as a keyword.</summary>
    public static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;

    /// <summary>A type as it is written in generated code, with its nullable annotations.</summary>
    public static string Type(ITypeSymbol type) => type.ToDisplayString(AnnotatedFormat);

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
        member.CanBeReferencedByName &&
        member is IPropertySymbol { IsIndexer: false } or IFieldSymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        // A static abstract or virtual member of an interface is reached through a type parameter, never by name.
        !(member.IsStatic && (member.IsAbstract || member.IsVirtual)) &&
        // A script reaches the members of object through itself, not through its context.
        !OverridesObjectMember(member);

    private static bool OverridesObjectMember(ISymbol member)
    {
        if (member is not IMethodSymbol { IsOverride: true } method)
        {
            return false;
        }

        while (method.OverriddenMethod is { } overridden)
        {
            method = overridden;
        }

        return method.ContainingType.SpecialType == SpecialType.System_Object;
    }

    private static ContextMember? Create(ISymbol member, LanguageVersion languageVersion)
    {
        var types = SignatureTypes(member).ToArray();
        var obsolete = IsObsolete(Original(member));
        if (types.Any(type => !CanBeWritten(type, obsolete)))
        {
            return null;
        }

        var writer = new StubWriter(oblivious: types.Any(IsOblivious), languageVersion);
        return member switch
        {
            IPropertySymbol property => writer.Property(property),
            IFieldSymbol field => writer.Field(field),
            IEventSymbol @event => writer.Event(@event),
            IMethodSymbol method => writer.Method(method),
            _ => null,
        };
    }

    /// <summary>The types that the stub of a member names.</summary>
    private static IEnumerable<ITypeSymbol> SignatureTypes(ISymbol member)
    {
        switch (member)
        {
            case IPropertySymbol property:
                yield return property.Type;
                break;
            case IFieldSymbol field:
                yield return field.Type;
                break;
            case IEventSymbol @event:
                yield return @event.Type;
                break;
            case IMethodSymbol method:
                yield return method.ReturnType;
                foreach (var parameter in method.Parameters)
                {
                    yield return parameter.Type;
                }

                foreach (var constraint in method.TypeParameters.SelectMany(parameter => parameter.ConstraintTypes))
                {
                    yield return constraint;
                }

                break;
        }
    }

    /// <summary>
    /// Whether a type can be written in the generated file: not a pointer (the file is not unsafe), not a type that
    /// cannot be resolved, and not a type that is obsolete as an error, unless the member itself is obsolete.
    /// </summary>
    private static bool CanBeWritten(ITypeSymbol type, bool memberIsObsolete) => type switch
    {
        IPointerTypeSymbol or IFunctionPointerTypeSymbol or IErrorTypeSymbol => false,
        IArrayTypeSymbol array => CanBeWritten(array.ElementType, memberIsObsolete),
        INamedTypeSymbol named =>
            (memberIsObsolete || !IsObsoleteAsError(named)) &&
            named.TypeArguments.All(argument => CanBeWritten(argument, memberIsObsolete)) &&
            (named.ContainingType is null || CanBeWritten(named.ContainingType, memberIsObsolete)),
        _ => true,
    };

    private static bool IsObsolete(ISymbol symbol) =>
        symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute");

    private static bool IsObsoleteAsError(ISymbol symbol) =>
        symbol.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute" &&
            attribute.ConstructorArguments.Length == 2 &&
            attribute.ConstructorArguments[1].Value is true);

    /// <summary>The member that <paramref name="member"/> overrides, followed to the root of the chain of overrides.</summary>
    private static ISymbol Original(ISymbol member)
    {
        switch (member)
        {
            case IMethodSymbol method:
                while (method.OverriddenMethod is { } overridden)
                {
                    method = overridden;
                }

                return method;
            case IPropertySymbol property:
                while (property.OverriddenProperty is { } overridden)
                {
                    property = overridden;
                }

                return property;
            case IEventSymbol @event:
                while (@event.OverriddenEvent is { } overridden)
                {
                    @event = overridden;
                }

                return @event;
            default:
                return member;
        }
    }

    /// <summary>Whether a type was compiled without nullable annotations, in whole or in part.</summary>
    private static bool IsOblivious(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => array.NullableAnnotation == NullableAnnotation.None || IsOblivious(array.ElementType),
        ITypeParameterSymbol parameter => parameter.NullableAnnotation == NullableAnnotation.None,
        IDynamicTypeSymbol dynamic => dynamic.NullableAnnotation == NullableAnnotation.None,
        INamedTypeSymbol named =>
            (named.IsReferenceType && named.NullableAnnotation == NullableAnnotation.None) || named.TypeArguments.Any(IsOblivious),
        _ => false,
    };

    /// <summary>A type with what C# ignores when it compares signatures removed.</summary>
    private static string Erased(ITypeSymbol type) => type switch
    {
        IDynamicTypeSymbol => "System.Object",
        ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } parameter => "!!" + parameter.Ordinal,
        ITypeParameterSymbol parameter => "!" + parameter.Name,
        IArrayTypeSymbol array => Erased(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
        IPointerTypeSymbol pointer => Erased(pointer.PointedAtType) + "*",
        INamedTypeSymbol named => Erased(named.TupleUnderlyingType ?? named),
        _ => type.ToDisplayString(),
    };

    private static string Erased(INamedTypeSymbol type)
    {
        var name = new StringBuilder(type.ContainingType is { } containing ? Erased(containing) : type.ContainingNamespace.ToDisplayString());
        name.Append('.').Append(type.MetadataName);
        if (type.TypeArguments.Length > 0)
        {
            name.Append('<').Append(string.Join(",", type.TypeArguments.Select(Erased))).Append('>');
        }

        return name.ToString();
    }

    /// <summary>Writes the stub of one member.</summary>
    private sealed class StubWriter
    {
        // The language versions that brought params collections and scoped parameters; LanguageVersion of the compiler
        // API this generator is built against has no names for them all.
        private const int ParamsCollections = 1300;
        private const int ScopedParameters = 1100;

        private readonly bool oblivious;
        private readonly int languageVersion;
        private readonly SymbolDisplayFormat format;

        public StubWriter(bool oblivious, LanguageVersion languageVersion)
        {
            this.oblivious = oblivious;
            this.languageVersion = (int)languageVersion;
            format = oblivious ? ObliviousFormat : AnnotatedFormat;
        }

        public ContextMember? Property(IPropertySymbol property)
        {
            var byReference = property.ReturnsByRefReadonly ? "ref readonly " : property.ReturnsByRef ? "ref " : "";

            // An override may declare one accessor and inherit the other.
            var getter = Accessor(property, static candidate => candidate.GetMethod) is { DeclaredAccessibility: Accessibility.Public } publicGetter
                ? publicGetter
                : null;
            var setter = byReference.Length == 0 &&
                         Accessor(property, static candidate => candidate.SetMethod) is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } publicSetter
                ? publicSetter
                : null;
            if (getter is null && setter is null)
            {
                return null;
            }

            // In metadata the nullable attributes of a property sit on its accessors: what the getter returns and what
            // the setter accepts. Written on the property, they mean the same.
            var original = (IPropertySymbol)Original(property);
            var attributes = MemberAttributes(property, original)
                .Concat(Attributes(getter is null ? Enumerable.Empty<AttributeData>() : getter.GetReturnTypeAttributes(), "", FlowAttributes, "MaybeNullAttribute", "NotNullAttribute"))
                .Concat(Attributes(setter is null ? Enumerable.Empty<AttributeData>() : setter.Parameters.Last().GetAttributes(), "", FlowAttributes, "AllowNullAttribute", "DisallowNullAttribute"))
                .Distinct(StringComparer.Ordinal);

            var accessors = new List<string>();
            if (getter is not null)
            {
                accessors.Add(string.Concat(MemberAttributes(getter, original.GetMethod ?? getter).Select(attribute => attribute + " ")) + "get => throw null!;");
            }

            if (setter is not null)
            {
                accessors.Add(string.Concat(MemberAttributes(setter, original.SetMethod ?? setter).Select(attribute => attribute + " ")) + "set { }");
            }

            return Member(
                property,
                isMethod: false,
                attributes,
                $"{Modifiers(property)}{byReference}{Type(property.Type)} {Escape(property.Name)} {{ {string.Join(" ", accessors)} }}");
        }

        public ContextMember Field(IFieldSymbol field)
        {
            string declaration;
            if (field.IsConst)
            {
                declaration = $"private const {Type(field.Type)} {Escape(field.Name)} = {Constant(field.Type, field.ConstantValue)};";
            }
            else
            {
                var modifiers = Modifiers(field) + (field.IsReadOnly ? "readonly " : "") + (field.IsVolatile ? "volatile " : "");

                // A reference is initialized, so that a non-nullable field is not reported as left null.
                var initializer = !field.Type.IsValueType && !oblivious ? " = default!" : "";
                declaration = $"{modifiers}{Type(field.Type)} {Escape(field.Name)}{initializer};";
            }

            return Member(field, isMethod: false, MemberAttributes(field, field), declaration);
        }

        public ContextMember Event(IEventSymbol @event) =>
            Member(
                @event,
                isMethod: false,
                MemberAttributes(@event, Original(@event)),
                $"{Modifiers(@event)}event {Type(@event.Type)} {Escape(@event.Name)} {{ add {{ }} remove {{ }} }}");

        public ContextMember Method(IMethodSymbol method)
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

            var original = (IMethodSymbol)Original(method);
            text.Append('(').Append(string.Join(", ", method.Parameters.Select(parameter => Parameter(parameter, original.Parameters[parameter.Ordinal])))).Append(')');
            foreach (var parameter in method.TypeParameters)
            {
                var constraints = Constraints(parameter);
                if (constraints.Count > 0)
                {
                    text.Append(" where ").Append(Escape(parameter.Name)).Append(" : ").Append(string.Join(", ", constraints));
                }
            }

            text.Append(" => throw null!;");
            var attributes = MemberAttributes(method, original).Concat(Attributes(method.GetReturnTypeAttributes(), "return: ", FlowAttributes));
            return Member(method, isMethod: true, attributes, text.ToString());
        }

        private ContextMember Member(ISymbol member, bool isMethod, IEnumerable<string> attributes, string declaration)
        {
            var lines = new List<string>();
            if (oblivious)
            {
                lines.Add("#nullable disable");
            }

            // A method has overloads, so a reference to it would need its parameter list; its documentation is not linked.
            if (!isMethod && !member.ContainingType.IsGenericType)
            {
                lines.Add($"/// <inheritdoc cref=\"{member.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{Escape(member.Name)}\"/>");
            }

            lines.AddRange(attributes);
            lines.Add(declaration);
            if (oblivious)
            {
                lines.Add("#nullable enable");
            }

            var signature = member is IMethodSymbol method ? SignatureOf(method) : member.Name;
            return new ContextMember(member.Name, signature, isMethod, string.Join("\n", lines));
        }

        private string Parameter(IParameterSymbol parameter, IParameterSymbol original)
        {
            var text = new StringBuilder();
            foreach (var attribute in MemberAttributes(parameter, original))
            {
                text.Append(attribute).Append(' ');
            }

            // Before C# 13 only an array can be params, so another params collection is written as a plain parameter,
            // and before C# 11 there is no scoped. An out parameter and a params parameter are scoped without saying so.
            if (parameter.IsParams && (parameter.Type is IArrayTypeSymbol || languageVersion >= ParamsCollections))
            {
                text.Append("params ");
            }
            else if (parameter.ScopedKind != ScopedKind.None && parameter.RefKind != RefKind.Out && languageVersion >= ScopedParameters)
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
                text.Append(" = ").Append(Constant(parameter.Type, parameter.ExplicitDefaultValue));
            }
            else if (parameter.IsOptional && !parameter.IsParams)
            {
                text.Append(" = default");
            }

            return text.ToString();
        }

        /// <summary>
        /// The attributes that change how a use of a member (or parameter, or accessor) compiles: those of nullable
        /// analysis from <paramref name="declared"/>, those that change binding from <paramref name="original"/>, the
        /// same symbol at the root of its chain of overrides.
        /// </summary>
        private IEnumerable<string> MemberAttributes(ISymbol declared, ISymbol original) =>
            Attributes(declared.GetAttributes(), "", FlowAttributes).Concat(Attributes(original.GetAttributes(), "", BindingAttributes));

        /// <summary>
        /// The attributes among <paramref name="attributes"/> whose type is in <paramref name="kinds"/>, written with
        /// <paramref name="target"/>; only those named in <paramref name="only"/>, when it is not empty.
        /// </summary>
        private IEnumerable<string> Attributes(IEnumerable<AttributeData> attributes, string target, HashSet<string> kinds, params string[] only)
        {
            foreach (var attribute in attributes)
            {
                if (attribute.AttributeClass is not { } type ||
                    !kinds.Contains(type.ToDisplayString()) ||
                    (only.Length > 0 && !only.Contains(type.Name)))
                {
                    continue;
                }

                var arguments = attribute.ConstructorArguments.Select(Constant)
                    .Concat(attribute.NamedArguments.Select(named => Constant(named.Value) is { } value ? $"{named.Key} = {value}" : null))
                    .ToArray();
                if (arguments.Any(argument => argument is null))
                {
                    continue;
                }

                yield return $"[{target}{type.ToDisplayString(ObliviousFormat)}({string.Join(", ", arguments)})]";
            }
        }

        /// <summary>An attribute argument written as C#, or <see langword="null"/> when it cannot be.</summary>
        private string? Constant(TypedConstant constant)
        {
            switch (constant.Kind)
            {
                case TypedConstantKind.Array:
                    if (constant.IsNull)
                    {
                        return "null";
                    }

                    var items = constant.Values.Select(Constant).ToArray();
                    return items.Any(item => item is null) ? null : $"new {Type(constant.Type!)} {{ {string.Join(", ", items)} }}";
                case TypedConstantKind.Type:
                    return constant.Value is ITypeSymbol type ? $"typeof({type.ToDisplayString(ObliviousFormat)})" : "null";
                case TypedConstantKind.Enum:
                    return $"({Type(constant.Type!)})({Literal(constant.Value!)})";
                case TypedConstantKind.Primitive:
                    return constant.Value is null ? "null" : Literal(constant.Value);
                default:
                    return null;
            }
        }

        /// <summary>A constant written as a value of <paramref name="type"/>.</summary>
        private string Constant(ITypeSymbol type, object? value)
        {
            if (value is null)
            {
                return "default";
            }

            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                type = nullable.TypeArguments[0];
            }

            return type.TypeKind == TypeKind.Enum ? $"({Type(type)})({Literal(value)})" : Literal(value);
        }

        private List<string> Constraints(ITypeParameterSymbol parameter)
        {
            var constraints = new List<string>();
            if (parameter.HasReferenceTypeConstraint)
            {
                constraints.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated && !oblivious ? "class?" : "class");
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

        private string Type(ITypeSymbol type) => type.ToDisplayString(format);

        private static string Modifiers(ISymbol member) => member.IsStatic ? "private static " : "private ";

        private static IMethodSymbol? Accessor(IPropertySymbol property, Func<IPropertySymbol, IMethodSymbol?> accessor)
        {
            for (var current = property; current is not null; current = current.OverriddenProperty)
            {
                if (accessor(current) is { } found)
                {
                    return found;
                }
            }

            return null;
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
    }
}

/// <summary>A context member and the private stub that stands for it in a script class.</summary>
/// <param name="Name">The name of the member.</param>
/// <param name="Signature">What tells it apart from members of the same name: the name, or for a method its signature.</param>
/// <param name="IsMethod">Whether it is a method.</param>
/// <param name="Stub">The lines of the stub: directives, documentation, attributes and declaration.</param>
internal sealed record ContextMember(string Name, string Signature, bool IsMethod, string Stub);
