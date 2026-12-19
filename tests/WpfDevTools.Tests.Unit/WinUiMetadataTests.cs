using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiMetadataTests
{
    [Fact]
    public void MetadataRequiresTheSelectedGenerationAndMatchingFrameworkProperty()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "metadata",
            Generation: 3, PropertyName: "Width");
        Assert.False(request.ValidRequest(false, elementsAvailable: true, dataAvailable: true));
        bool Allowed(WinUiMessage item) => item.ValidRequest(false, elementsAvailable: true, metadataAvailable: true);
        Assert.True(Allowed(request));
        Assert.False(Allowed(request with { Duration = 1 }));
        Assert.False(Allowed(request with { SdkName = "Other" }));
        Assert.False(Allowed(request with { Generation = null }));
        Assert.False(Allowed(request with { PropertyName = "Button.Width" }));
        Assert.False(Allowed(request with { PropertyName = "Row" }));
        WinUiMessage Reply(string qualifiedName, object value, string type = "Border")
        {
            var message = JsonSerializer.SerializeToNode(request with { PropertyName = null }, PipeFrame.Options)!;
            message["definition"] = JsonSerializer.SerializeToNode(new
                { targetType = type, qualifiedName, defaultValue = value }, PipeFrame.Options);
            return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }

        var width = Reply("FrameworkElement.Width", "NaN");
        Assert.True(width.ValidResponse(request));
        Assert.True(width.ValidResponse(request with { PropertyName = "FrameworkElement.Width" }));
        Assert.False(width.ValidResponse(request with { PropertyName = "Height" }));
        Assert.False(width.ValidResponse(request with { PropertyName = "width" }));
        Assert.False((width with { Generation = 4 }).ValidResponse(request));
        Assert.False((width with { Error = "UnsupportedProperty" }).ValidResponse(request));
        Assert.False((width with { Status = "Binding" }).ValidResponse(request));
        Assert.False((width with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
        Assert.False(Reply("FrameworkElement.Width", "text").ValidResponse(request));
        Assert.False(Reply("FrameworkElement.Width", 10, "an app string").ValidResponse(request));
        Assert.False(Reply("FrameworkElement.Width", new { secret = 1 }).ValidResponse(request));
        Assert.False(Reply("UIElement.Visibility", "Private").ValidResponse(request with { PropertyName = "Visibility" }));
        Assert.True(Reply("Grid.Row", 0).ValidResponse(request with { PropertyName = "Grid.Row" }));
        Assert.False(Reply("Grid.Row", 1.5).ValidResponse(request with { PropertyName = "Grid.Row" }));
        Assert.False(Reply("Grid.Row", 0).ValidResponse(request with { PropertyName = "Row" }));
        Assert.True((request with { PropertyName = null, Error = "StaleElement" }).ValidResponse(request));
    }
}
