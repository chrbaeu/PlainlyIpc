namespace PlainlyIpc.Tests.Internal;

internal sealed class MemoryStreamExtensionsTests
{
    [Test]
    public async Task ReadIntRejectsTruncatedValue()
    {
        using MemoryStream stream = new(new byte[3]);
        await Assert.That(() => { stream.ReadInt(); }).Throws<EndOfStreamException>();
    }

    [Test]
    public async Task ReadLongRejectsTruncatedValue()
    {
        using MemoryStream stream = new(new byte[7]);
        await Assert.That(() => { stream.ReadLong(); }).Throws<EndOfStreamException>();
    }

    [Test]
    public async Task ReadArrayRejectsTruncatedPayload()
    {
        using MemoryStream stream = new();
        stream.WriteInt(2);
        stream.WriteByte(42);
        stream.Position = 0;

        await Assert.That(() => { stream.ReadArray(); }).Throws<EndOfStreamException>();
    }

    [Test]
    public async Task ReadArrayRejectsNegativeLength()
    {
        using MemoryStream stream = new(BitConverter.GetBytes(-1));
        await Assert.That(() => { stream.ReadArray(); }).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments(-1)]
    [Arguments(2)]
    public async Task ReadArrayArrayRejectsInvalidCount(int count)
    {
        using MemoryStream stream = new();
        stream.WriteInt(count);
        stream.WriteInt(0);
        stream.Position = 0;

        await Assert.That(() => { stream.ReadArrayArray(); }).Throws<InvalidDataException>();
    }

    [Test]
    public async Task ReadArrayArrayPreservesEmptyElements()
    {
        using MemoryStream stream = new();
        stream.WriteArrayArray([[], [42], []]);
        stream.Position = 0;

        var result = stream.ReadArrayArray();
        await Assert.That(result.Length).IsEqualTo(3);
        await Assert.That(result[0].Length).IsEqualTo(0);
        await Assert.That(result[1]).IsEquivalentTo(new byte[] { 42 });
        await Assert.That(result[2].Length).IsEqualTo(0);
    }
}
