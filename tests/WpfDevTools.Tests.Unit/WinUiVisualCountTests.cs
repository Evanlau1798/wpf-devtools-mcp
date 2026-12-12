using System.Text.Json;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiVisualCountTests
{
    private const string Tree = """
        [{"handle":"1","type":"Microsoft.UI.Xaml.Controls.Grid","childCount":2,"children":[
          {"handle":"2","type":"Microsoft.UI.Xaml.Controls.StackPanel","childCount":1,"children":[
            {"handle":"3","name":"Text","type":"Microsoft.UI.Xaml.Controls.TextBlock","childCount":1,"children":[
              {"handle":"4","type":"TemplatePart","childCount":0,"children":[]}]}]},
          {"handle":"5","type":"Other","childCount":0,"children":[]}]}]
        """;

    private static JsonElement Read(string data) => JsonSerializer.Deserialize<JsonElement>(data);

    [Fact]
    public void UsesOnlyTheValidatedSurfaceAndTheSameFieldInstance()
    {
        var tree = Read(Tree);
        var original = WinUiResponse.Locate(tree, "1", "Text", "Key");
        Assert.Equal(5, WinUiResponse.Count(tree, "1", null));
        Assert.Equal(2, WinUiResponse.Count(tree, "1", original));
        foreach (var handle in new[] { "2", "3" })
        {
            var moved = Read(Tree.Replace($"\"{handle}\"", "\"1234\""));
            Assert.Equal("StaleElement", Assert.Throws<WinUiFault>(() =>
                WinUiResponse.Count(moved, "1", original)).Message);
        }
        Assert.Throws<WinUiFault>(() => WinUiResponse.Count(tree, "10", null));
    }

    [Theory]
    [InlineData("\"5\"", "\"3\"")]
    [InlineData("\"5\"", "\"00\"")]
    [InlineData("\"childCount\":2", "\"childCount\":3")]
    [InlineData("\"Other\"", "\"\"")]
    public void NoPartialTotalForMalformedSiblings(string before, string after)
    {
        var original = WinUiResponse.Locate(Read(Tree), "1", "Text", "Key");
        var malformed = Read(Tree.Replace(before, after));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Count(malformed, "1", null));
        Assert.Throws<WinUiFault>(() => WinUiResponse.Count(malformed, "1", original));
    }

    [Fact]
    public void EnforcesTheLimitAcrossTheWholeSurface()
    {
        var children = Enumerable.Range(2, 12000)
            .Select(i => new { handle = i.ToString(), type = "Item", childCount = 0, children = Array.Empty<object>() });
        JsonElement Build(int count) => JsonSerializer.SerializeToElement(new[]
            { new { handle = "1", type = "Root", childCount = count, children = children.Take(count) } });
        Assert.Equal(12000, WinUiResponse.Count(Build(11999), "1", null));
        Assert.Equal("TreeLimit", Assert.Throws<WinUiFault>(() => WinUiResponse.Count(Build(12000), "1", null)).Message);
    }
}
