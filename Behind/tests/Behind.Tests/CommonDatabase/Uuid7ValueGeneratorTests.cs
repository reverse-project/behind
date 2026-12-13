using Behind.Common.Database.Generators;

namespace Behind.Tests.CommonDatabase;

public class Uuid7ValueGeneratorTests
{


    [Fact]
    public void GeneratesTemporaryValues_IsFalse()
    {
        var gen = new Uuid7ValueGenerator();
        Assert.False(gen.GeneratesTemporaryValues);
    }

    [Fact]
    public void Next_ReturnsNonEmptyGuid()
    {
        var gen = new Uuid7ValueGenerator();
        var guid = gen.Next(null!);
        Assert.NotEqual(Guid.Empty, guid);
    }

    [Fact]
    public void Next_TwoSuccessiveCalls_ReturnDifferentGuids()
    {
        var gen = new Uuid7ValueGenerator();
        var g1 = gen.Next(null!);
        var g2 = gen.Next(null!);
        Assert.NotEqual(g1, g2);
    }

    [Fact]
    public void Next_ReturnsVersion7Guid()
    {

        var gen = new Uuid7ValueGenerator();
        var guid = gen.Next(null!);


        Span<byte> bytes = stackalloc byte[16];
        guid.TryWriteBytes(bytes, bigEndian: true, out _);


        int version = (bytes[6] >> 4) & 0xF;
        Assert.Equal(7, version);
    }
}
