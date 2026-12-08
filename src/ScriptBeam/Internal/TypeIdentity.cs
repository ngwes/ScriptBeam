namespace ScriptBeam.Internal;

/// <summary>
/// The identity of a type as stored in a cache entry: full name and simple assembly name, recursively for generic
/// arguments, without assembly versions.
/// </summary>
internal static class TypeIdentity
{
    public static string Of(Type type) => $"{Name(type)}, {type.Assembly.GetName().Name}";

    private static string Name(Type type) =>
        type.IsArray ? $"{Name(type.GetElementType()!)}[{new string(',', type.GetArrayRank() - 1)}]"
        : type.IsConstructedGenericType
            ? $"{type.GetGenericTypeDefinition().FullName}[[{string.Join("],[", type.GetGenericArguments().Select(Of))}]]"
        : type.FullName ?? type.Name;
}
