using System.Buffers.Binary;
using ScriptBeam.Internal;

namespace ScriptBeam.Tests.Cache;

public class CacheEntrySerializerTests
{
    private static readonly byte[] Magic = [0x53, 0x42, 0x45, 0x4D];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_entry_survives_a_round_trip(bool withPdb)
    {
        var entry = Sample(withPdb);

        Assert.True(CacheEntrySerializer.TryDeserialize(CacheEntrySerializer.Serialize(entry), out var read));

        Assert.Equal(entry.ContextTypeId, read.ContextTypeId);
        Assert.Equal(entry.ResultTypeId, read.ResultTypeId);
        Assert.Equal(entry.Script.EntryTypeName, read.Script.EntryTypeName);
        Assert.Equal(entry.Script.EntryMethodName, read.Script.EntryMethodName);
        Assert.Equal(entry.Script.Assembly, read.Script.Assembly);
        if (withPdb)
        {
            Assert.Equal(entry.Script.Pdb, read.Script.Pdb);
        }
        else
        {
            Assert.Null(read.Script.Pdb);
        }
    }

    [Fact]
    public void An_entry_starts_with_the_magic_bytes_and_format_version_one()
    {
        var data = CacheEntrySerializer.Serialize(Sample(withPdb: true));

        Assert.Equal([.. Magic, 1], data[..5]);
    }

    [Fact]
    public void An_empty_array_is_unreadable() => AssertUnreadable([]);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_valid_header_followed_by_random_bytes_is_unreadable(int seed)
    {
        // Twelve bytes are one short of the smallest well-formed body, so no seed can produce a readable entry.
        var noise = new byte[12];
        new Random(seed).NextBytes(noise);

        AssertUnreadable([.. Magic, 1, .. noise]);
    }

    [Fact]
    public void A_hand_written_entry_with_a_valid_first_string_is_readable()
    {
        Assert.True(CacheEntrySerializer.TryDeserialize(HandWritten([1, (byte)'A']), out var entry));
        Assert.Equal("A", entry.ContextTypeId);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF })] // malformed 7-bit length
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x0F })] // 7-bit length that decodes as -1
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x07 })] // int.MaxValue, more than the bytes left
    [InlineData(new byte[] { 0xC8, 0x01, (byte)'A' })] // 200, more than the bytes left
    [InlineData(new byte[] { 2, 0xC3, 0x28 })] // invalid UTF-8
    public void An_entry_whose_first_string_is_malformed_is_unreadable(byte[] firstString) =>
        AssertUnreadable(HandWritten(firstString));

    [Fact]
    public void An_entry_with_an_empty_assembly_is_unreadable() =>
        AssertUnreadable(HandWritten([1, (byte)'A'], assembly: []));

    [Fact]
    public void An_entry_cut_at_any_length_is_unreadable()
    {
        var data = CacheEntrySerializer.Serialize(Sample(withPdb: true));

        for (var length = 0; length < data.Length; length++)
        {
            Assert.False(CacheEntrySerializer.TryDeserialize(data[..length], out var entry), $"Read an entry cut at {length} bytes.");
            Assert.Null(entry);
        }
    }

    [Fact]
    public void An_entry_followed_by_an_extra_byte_is_unreadable() =>
        AssertUnreadable([.. CacheEntrySerializer.Serialize(Sample(withPdb: true)), 0]);

    [Fact]
    public void An_entry_with_an_unknown_format_version_is_unreadable()
    {
        var data = CacheEntrySerializer.Serialize(Sample(withPdb: true));
        data[4] = 2;

        AssertUnreadable(data);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void An_entry_with_a_wrong_assembly_length_is_unreadable(int length)
    {
        var sample = Sample(withPdb: true);
        var data = CacheEntrySerializer.Serialize(sample);
        var pdbLengthOffset = data.Length - sample.Script.Pdb!.Length - sizeof(int);
        var assemblyLengthOffset = pdbLengthOffset - sample.Script.Assembly.Length - sizeof(int);
        Assert.Equal(sample.Script.Assembly.Length, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(assemblyLengthOffset)));

        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(assemblyLengthOffset), length);

        AssertUnreadable(data);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void An_entry_with_a_wrong_pdb_length_is_unreadable(int length)
    {
        var sample = Sample(withPdb: true);
        var data = CacheEntrySerializer.Serialize(sample);
        var pdbLengthOffset = data.Length - sample.Script.Pdb!.Length - sizeof(int);
        Assert.Equal(sample.Script.Pdb.Length, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pdbLengthOffset)));

        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(pdbLengthOffset), length);

        AssertUnreadable(data);
    }

    private static void AssertUnreadable(byte[] data)
    {
        Assert.False(CacheEntrySerializer.TryDeserialize(data, out var entry));
        Assert.Null(entry);
    }

    // A well-formed entry written byte by byte, except for the first string, which is copied as given
    // (length prefix included), and the assembly, which may be empty. No PDB.
    private static byte[] HandWritten(byte[] firstString, byte[]? assembly = null)
    {
        assembly ??= [0x4D, 0x5A];
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Magic);
            writer.Write((byte)1);
            writer.Write(firstString);
            writer.Write("System.Decimal, System.Private.CoreLib");
            writer.Write("Submission#0");
            writer.Write("<Factory>");
            writer.Write(assembly.Length);
            writer.Write(assembly);
            writer.Write(0);
        }

        return stream.ToArray();
    }

    private static CacheEntry Sample(bool withPdb) =>
        new(
            "ScriptBeam.Tests.Fixtures.OrderContext, ScriptBeam.Tests",
            "System.Decimal, System.Private.CoreLib",
            new CompiledScript(
                Enumerable.Range(0, 300).Select(i => (byte)(i * 7)).ToArray(),
                withPdb ? Enumerable.Range(0, 40).Select(i => (byte)(255 - i)).ToArray() : null,
                "Submission#0",
                "<Factory>"));
}
