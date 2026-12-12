using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class InspectionProtocolTests
{
    [Theory]
    [InlineData("""{"id":1,"method":"summary","method":"inspect","targetId":"00000000-0000-0000-0000-000000000000","elementId":null}""")]
    [InlineData("""{"id":1,"method":"summary","targetId":"00000000-0000-0000-0000-000000000000","elementId":null,"approved":true}""")]
    [InlineData("""{"id":1,"method":"summary","targetId":null}""")]
    [InlineData("""{"id":1,"method":"summary","TargetId":null}""")]
    [InlineData("""{"method":"summary"}""")]
    [InlineData("null")]
    public async Task RejectsUnrecognizedOrRepeatedFieldsAndMissingIdentifiers(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        using var data = new MemoryStream();
        data.Write(BitConverter.GetBytes(bytes.Length));
        data.Write(bytes);
        data.Position = 0;
        await Assert.ThrowsAsync<JsonException>(() => InspectionProtocol.ReadAsync<InspectionRequest>(data, default));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(131073)]
    [InlineData(int.MaxValue)]
    public async Task RejectsInvalidLengthBeforeReadingOrAllocatingPayload(int length)
    {
        using var data = new MemoryStream(BitConverter.GetBytes(length));
        await Assert.ThrowsAsync<InvalidDataException>(() => InspectionProtocol.ReadAsync<InspectionRequest>(data, default));
    }

    [Fact]
    public async Task DoesNotWritePartOfAnOversizedMessage()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            InspectionProtocol.WriteAsync(stream, new string('a', 131072), default));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public async Task ReadsExactlyOneMessageEvenWhenTheStreamSplitsItAcrossReads()
    {
        using var data = new FragmentedStream();
        var first = new InspectionRequest(1, "summary", Guid.NewGuid(), null);
        var second = new InspectionRequest(2, "inspect", first.TargetId, Guid.NewGuid().ToString("N"));
        await InspectionProtocol.WriteAsync(data, first, default);
        var length = data.Length;
        await InspectionProtocol.WriteAsync(data, second, default);
        Assert.Equal(length - 4, BinaryPrimitives.ReadInt32LittleEndian(data.GetBuffer()));
        data.Position = 0;
        Assert.Equal(first, await InspectionProtocol.ReadAsync<InspectionRequest>(data, default));
        Assert.Equal(length, data.Position);
        Assert.Equal(second, await InspectionProtocol.ReadAsync<InspectionRequest>(data, default));
    }

    [Fact]
    public async Task ATruncatedFrameCannotBeTreatedAsACompleteReply()
    {
        using var stream = new MemoryStream();
        await InspectionProtocol.WriteAsync(stream, new InspectionResponse(1, Guid.NewGuid()), default);
        stream.SetLength(stream.Length - 1);
        stream.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            InspectionProtocol.ReadAsync<InspectionResponse>(stream, default));
    }

    [Fact]
    public async Task CancelledReadsDoNotConsumeTheNextRequest()
    {
        using var stream = new MemoryStream(new byte[24]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InspectionProtocol.ReadAsync<InspectionRequest>(stream, new CancellationToken(true)));
        Assert.Equal(0, stream.Position);
    }

    private sealed class FragmentedStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], cancellationToken);
    }
}
