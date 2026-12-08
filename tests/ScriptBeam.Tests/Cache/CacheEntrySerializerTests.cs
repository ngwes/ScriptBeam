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
    public void The_magic_bytes_followed_by_random_bytes_are_unreadable(int seed)
    {
        var noise = new byte[12];
        new Random(seed).NextBytes(noise);

        AssertUnreadable([.. Magic, .. noise]);
    }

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
