using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace ScriptBeam.Internal;

/// <summary>
/// Converts a <see cref="CacheEntry"/> to the bytes stored in the cache, and back.
/// </summary>
/// <remarks>
/// Layout, little-endian: the magic bytes <c>SBEM</c>; one byte of format version; the context type identity, the
/// result type identity, the entry type name and the entry method name, as length-prefixed UTF-8 strings; the assembly
/// length (greater than zero) and bytes; the PDB length (zero when there is no PDB) and bytes. Nothing follows.
/// </remarks>
internal static class CacheEntrySerializer
{
    private const byte FormatVersion = 1;

    private static readonly byte[] Magic = [0x53, 0x42, 0x45, 0x4D];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static byte[] Serialize(CacheEntry entry)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Utf8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(FormatVersion);
            writer.Write(entry.ContextTypeId);
            writer.Write(entry.ResultTypeId);
            writer.Write(entry.Script.EntryTypeName);
            writer.Write(entry.Script.EntryMethodName);
            writer.Write(entry.Script.Assembly.Length);
            writer.Write(entry.Script.Assembly);
            var pdb = entry.Script.Pdb ?? [];
            writer.Write(pdb.Length);
            writer.Write(pdb);
        }

        return stream.ToArray();
    }

    public static bool TryDeserialize(byte[] data, [NotNullWhen(true)] out CacheEntry? entry)
    {
        entry = null;
        if (data.Length < Magic.Length + 1 || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic) || data[Magic.Length] != FormatVersion)
        {
            return false;
        }

        using var stream = new MemoryStream(data, writable: false);
        using var reader = new BinaryReader(stream, Utf8);
        stream.Position = Magic.Length + 1;
        try
        {
            if (!TryReadString(reader, out var contextTypeId)
                || !TryReadString(reader, out var resultTypeId)
                || !TryReadString(reader, out var entryTypeName)
                || !TryReadString(reader, out var entryMethodName)
                || !TryReadBytes(reader, out var assembly)
                || assembly.Length == 0
                || !TryReadBytes(reader, out var pdb)
                || stream.Position != stream.Length)
            {
                return false;
            }

            entry = new CacheEntry(
                contextTypeId,
                resultTypeId,
                new CompiledScript(assembly, pdb.Length == 0 ? null : pdb, entryTypeName, entryMethodName));
            return true;
        }
        catch (Exception ex) when (ex is EndOfStreamException or FormatException or DecoderFallbackException)
        {
            return false;
        }
    }

    private static bool TryReadString(BinaryReader reader, [NotNullWhen(true)] out string? value)
    {
        value = null;
        var length = reader.Read7BitEncodedInt();
        if (length < 0 || length > Remaining(reader))
        {
            return false;
        }

        value = Utf8.GetString(reader.ReadBytes(length));
        return true;
    }

    private static bool TryReadBytes(BinaryReader reader, [NotNullWhen(true)] out byte[]? value)
    {
        value = null;
        if (Remaining(reader) < sizeof(int))
        {
            return false;
        }

        var length = reader.ReadInt32();
        if (length < 0 || length > Remaining(reader))
        {
            return false;
        }

        value = reader.ReadBytes(length);
        return true;
    }

    private static long Remaining(BinaryReader reader) => reader.BaseStream.Length - reader.BaseStream.Position;
}
