using System.Diagnostics.CodeAnalysis;

namespace ScriptBeam.Internal;

/// <summary>
/// Converts a <see cref="CacheEntry"/> to the bytes stored in the cache, and back.
/// </summary>
internal static class CacheEntrySerializer
{
    public static byte[] Serialize(CacheEntry entry) => throw new NotImplementedException();

    public static bool TryDeserialize(byte[] data, [NotNullWhen(true)] out CacheEntry? entry) => throw new NotImplementedException();
}
