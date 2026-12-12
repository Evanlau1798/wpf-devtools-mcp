using System.IO;
using System.Text;
using System.Text.Json;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinAppWireTests
{
    private const string Reply = """{"ok":true,"processId":222,"method":"Surface.list","result":{"surfaces":[{"hostVisible":true,"window":"998","rootHandle":"117440819"}]}}""";

    [Theory]
    [InlineData(1, "222", "222")]
    [InlineData(0, "222", "333")]
    [InlineData(0, "true", "false")]
    [InlineData(0, "Surface.list", "Other")]
    [InlineData(0, "998", "1000")]
    [InlineData(0, "117440819", "-1")]
    [InlineData(0, "117440819", "01")]
    [InlineData(0, "rootHandle", "missing")]
    [InlineData(0, "\"ok\":true", "\"ok\":false,\"ok\":true")]
    [InlineData(0, "}}", "}")]
    public void RejectsWrongCommandOrSurface(int exit, string from, string to)
    {
        Assert.Equal("117440819", Parse(0, Reply));
        Assert.Throws<WinUiFault>(() => Parse(exit, Reply.Replace(from, to)));
    }

    private static string Parse(int exit, string json)
    {
        using var doc = WinAppWire.Parse(Encoding.UTF8.GetBytes(json), exit, 222, "Surface.list");
        return WinAppWire.Root(doc, 998);
    }

    [Fact]
    public async Task RejectsOversizeBeforeReadingTheRemainder()
    {
        using var stream = new MemoryStream(new byte[100_000]);
        await Assert.ThrowsAsync<WinUiFault>(() => WinAppWire.Collect(stream, 4096, CancellationToken.None));
        Assert.InRange(stream.Position, 4097, 8192);
    }

    [Fact]
    public async Task BoundedCollectionHonoursCancellation()
    {
        using var stream = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WinAppWire.Collect(stream, 4096, new CancellationToken(true)));
        Assert.Equal(0, stream.Position);
    }
}
