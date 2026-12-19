using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiLayoutValueTests
{
    [Fact]
    public void ReadingsStayWithinOneSelectedPropertyAndNeverImplyAnEditOrSource()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "layoutValue",
            Generation: 3, PropertyName: "Width");
        Assert.False(request.ValidRequest(false, elementsAvailable: true, metadataAvailable: true));

        WinUiMessage Reply(object value, object animationBase, string local = "Present",
            string expression = "Observed", string key = "FrameworkElement.Width", string type = "Border")
        {
            var message = JsonSerializer.SerializeToNode(request with { PropertyName = null }, PipeFrame.Options)!;
            message["layoutValue"] = JsonSerializer.SerializeToNode(new
            {
                targetType = type, qualifiedName = key, value, animationBase,
                localState = local, bindingExpression = expression
            }, PipeFrame.Options);
            return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }

        bool Allowed(WinUiMessage message) => message.ValidRequest(false, elementsAvailable: true, layoutValues: true);
        Assert.True(Allowed(request));
        Assert.False(Allowed(request with { LayoutValues = true }));
        Assert.False(Allowed(request with { PropertyName = "ActualWidth" }));
        Assert.False(Allowed(request with { PropertyName = "Width", Generation = 0 }));
        Assert.False(Allowed(request with { PropertyName = "Text" }));
        Assert.False(Allowed(request with { ModelCursor = "unknown" }));
        Assert.False(Allowed(request with { Duration = 1 }));
        var live = Reply(81.5, 41.5);
        Assert.False(Allowed(request with { LayoutValue = live.LayoutValue }));
        Assert.True(live.ValidResponse(request));
        Assert.True(live.ValidResponse(request with { PropertyName = "FrameworkElement.Width" }));
        Assert.False(live.ValidResponse(request with { PropertyName = "Height" }));
        Assert.False((live with { Generation = 4 }).ValidResponse(request));
        Assert.False((live with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((live with { Status = "Binding" }).ValidResponse(request));
        Assert.False((live with { Method = "metadata" }).ValidResponse(request with { Method = "metadata" }));
        Assert.True(Reply("NaN", "NaN", "Unset", "Unknown").ValidResponse(request));
        Assert.False(Reply(42, "text").ValidResponse(request));
        Assert.False(Reply(42, new { internalValue = 1 }).ValidResponse(request));
        Assert.False(Reply(new { data = 5 }, 42).ValidResponse(request));
        Assert.False(Reply(41, 41, "Style").ValidResponse(request));
        Assert.False(Reply(41, 41, expression: "Literal").ValidResponse(request));
        Assert.False(Reply(41, 41, type: "private data").ValidResponse(request));
        Assert.False(Reply(1, 1, key: "FrameworkElement.ActualWidth").ValidResponse(request with { PropertyName = "ActualWidth" }));
        Assert.True(Reply(2, 2, key: "Grid.Row").ValidResponse(request with { PropertyName = "Grid.Row" }));
        Assert.True((request with { PropertyName = null, Error = "ValueUnavailable" }).ValidResponse(request));
    }
}
