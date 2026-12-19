using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiXamlTests
{
    private static WinUiMessage Request() => new(1, 4, Guid.NewGuid(), Guid.NewGuid(), "xaml", Generation: 8);

    private static SnippetNode Shape(string tag, int? parent = null) => new(parent, tag, tag, [], [], [], []);

    private static WinUiMessage Reply(WinUiMessage request, params SnippetNode[] rows)
    {
        var message = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
        message["snippet"] = JsonSerializer.SerializeToNode(rows, PipeFrame.Options);
        return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
    }

    [Fact]
    public void OnlyTheSelectedGenerationCanReturnAnUnmixedSnippet()
    {
        var request = Request();
        Assert.False(request.ValidRequest(false, elementsAvailable: true, contentTrees: true));
        Assert.True(request.ValidRequest(false, elementsAvailable: true, xamlSnippets: true));
        Assert.False((request with { Generation = null }).ValidRequest(false, elementsAvailable: true, xamlSnippets: true));
        Assert.False((request with { Query = new() }).ValidRequest(false, elementsAvailable: true, xamlSnippets: true));
        Assert.False((request with { PropertyName = "Width" }).ValidRequest(false, elementsAvailable: true, xamlSnippets: true));
        var response = Reply(request, Shape("StackPanel"), Shape("Border", 0), Shape("TextBlock", 1));
        Assert.True(response.ValidResponse(request));
        Assert.False((response with { Generation = 7 }).ValidResponse(request));
        Assert.False((response with { Duration = 10 }).ValidResponse(request));
        Assert.False((response with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((response with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
        Assert.False(request.ValidResponse(request));
        foreach (string error in new[] { "StaleElement", "XamlLimit", "XamlUnavailable" })
            Assert.True((request with { Error = error }).ValidResponse(request));
        Assert.False((request with { Error = "unknown" }).ValidResponse(request));
    }

    [Fact]
    public void ClosedVocabularyAndContentModelRejectMalformedNodes()
    {
        var request = Request();
        var panel = Shape("StackPanel");
        bool Valid(params SnippetNode[] rows) => Reply(request, rows).ValidResponse(request);
        Assert.True(Valid(panel with { Attributes = new() { ["Orientation"] = "Horizontal", ["Width"] = "12.5" } }));
        Assert.False(Valid());
        Assert.False(Valid(null!, panel));
        Assert.False(Valid(Shape("TextBox")));
        Assert.False(Valid(Shape("Window")));
        Assert.False(Valid(panel, panel));
        Assert.False(Valid(panel, Shape("Button", 1)));
        Assert.False(Valid(Shape("TextBlock"), Shape("Border", 0)));
        Assert.False(Valid(Shape("Border"), Shape("Button", 0), Shape("Border", 0)));
        Assert.False(Valid(panel, Shape("StackPanel", 0), Shape("Button", 0), Shape("TextBlock", 1)));
        Assert.Throws<JsonException>(() => Reply(request, panel with { Attributes = null! }));
        Assert.False((request with { Snippet = [panel with { Attributes = null! }] }).ValidResponse(request));
        Assert.False(Valid(panel with { Rows = ["Auto"] }));
        Assert.False(Valid(panel with { Omissions = ["user content"] }));
        Assert.False(Valid(panel with { Attributes = new() { ["Clicked"] = "Handler" } }));
        Assert.False(Valid(panel with { Attributes = new() { ["Width"] = "{Binding}" } }));
        Assert.False(Valid(panel with { Attributes = new() { ["Width"] = "NaN" } }));
        Assert.False(Valid(panel with { Attributes = new() { ["Width"] = "-1" } }));
        Assert.False(Valid(panel with { Attributes = new() { ["Width"] = "10" }, Omissions = ["Dynamic:Width"] }));
        Assert.False(Valid(panel with { Attributes = new() { ["Name"] = "one" } },
            Shape("Border", 0) with { Attributes = new() { ["Name"] = "one" } }));
        Assert.False(Valid(Enumerable.Range(0, 130).Select(i => Shape("StackPanel", i == 0 ? null : 0)).ToArray()));
        Assert.False(Valid(Enumerable.Range(0, 52).Select(i => Shape("Border", i == 0 ? null : i - 1)).ToArray()));
    }
}
