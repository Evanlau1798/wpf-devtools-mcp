using System.Text.Json;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public class WinUiLayoutTests
{
    private const string Example = """
        {"handle":"109","actual":{"w":120,"h":64},"desired":{"w":126,"h":70},"render":{"w":120,"h":64},
        "offset":{"x":123,"y":-2},"inParent":{"x":103,"y":-12},"parent":{"name":"Private"}}
        """;

    [Fact]
    public void LayoutProjectsOnlyAvailableMeasurementsAndTheirOwnCoordinateFrames()
    {
        using var doc = JsonDocument.Parse(Example);
        var layout = WinUiLayout.Read(doc.RootElement, "109");
        Assert.Equal(120, layout.Actual!.Width);
        Assert.Equal(70, layout.Desired!.Height);
        Assert.Equal(64, layout.Render!.Height);
        Assert.Equal(-2, layout.RootOrigin!.Y);
        Assert.Equal(-12, layout.ParentOrigin!.Y);
        Assert.DoesNotContain("Private", JsonSerializer.Serialize(layout));
        using var one = JsonDocument.Parse("""{"handle":"109","actual":{"w":0,"h":0}}""");
        var partial = WinUiLayout.Read(one.RootElement, "109");
        Assert.Equal(0, partial.Actual!.Height);
        Assert.Null(partial.Desired);
        Assert.Null(partial.Render);
        Assert.Null(partial.ParentOrigin);
        Assert.Null(partial.RootOrigin);
    }

    [Theory]
    [InlineData("109", "110")]
    [InlineData("120", "-1")]
    [InlineData("120", "1e400")]
    [InlineData("123", "null")]
    [InlineData("103", "\"103\"")]
    [InlineData("\"h\":70", "\"z\":70")]
    public void LayoutRejectsMismatchedInstancesAndMalformedMetrics(string old, string replacement)
    {
        using var doc = JsonDocument.Parse(Example.Replace(old, replacement, StringComparison.Ordinal));
        Assert.Throws<WinUiFault>(() => WinUiLayout.Read(doc.RootElement, "109"));
    }
}
