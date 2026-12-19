using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiStyleTests
{
    [Fact]
    public void StylesRejectMixedOriginsWrongIdentitiesRepeatedInstancesAndUnboundedChains()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "styles", Generation: 3);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, metadataAvailable: true));
        bool Allowed(WinUiMessage item) => item.ValidRequest(false, elementsAvailable: true, stylesAvailable: true);
        Assert.True(Allowed(request));
        Assert.False(Allowed(request with { Duration = 1 }));
        Assert.False(Allowed(request with { SdkName = "Other" }));
        Assert.False(Allowed(request with { Generation = null }));
        Assert.False(Allowed(request with { PropertyName = "Style" }));
        Assert.False(Allowed(request with { ExplicitStyles = true }));
        object Row(Guid instance, string type = "Button", int count = 2) =>
            new { instance, targetType = type, isSealed = true, setterCount = count };
        WinUiMessage Reply(string localState, params object[] chain)
        {
            var message = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
            message["styleChain"] = JsonSerializer.SerializeToNode(new { localState, chain }, PipeFrame.Options);
            return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }

        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var ok = Reply("Style", Row(first), Row(second, "Control"));
        Assert.True(ok.ValidResponse(request));
        Assert.True(Reply("Unset").ValidResponse(request));
        Assert.True(Reply("Null").ValidResponse(request));
        Assert.False(Reply("Style").ValidResponse(request));
        Assert.False(Reply("Unset", Row(first)).ValidResponse(request));
        Assert.False(Reply("Null", Row(first)).ValidResponse(request));
        Assert.False(Reply("Implicit").ValidResponse(request));
        Assert.False(Reply("Style", Row(first), Row(first)).ValidResponse(request));
        Assert.False(Reply("Style", Row(Guid.Empty)).ValidResponse(request));
        Assert.False(Reply("Style", Row(first, "private style")).ValidResponse(request));
        Assert.False(Reply("Style", Row(first, count: -1)).ValidResponse(request));
        Assert.False(Reply("Style", [null!]).ValidResponse(request));
        var maximum = Enumerable.Range(0, 32).Select(_ => Row(Guid.NewGuid())).ToArray();
        Assert.True(Reply("Style", maximum).ValidResponse(request));
        Assert.False(Reply("Style", [.. maximum, Row(first)]).ValidResponse(request));
        Assert.False((ok with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((ok with { Generation = 4 }).ValidResponse(request));
        Assert.False((ok with { Status = "Binding" }).ValidResponse(request));
        Assert.False((ok with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
        Assert.True((request with { Error = "StylesUnavailable" }).ValidResponse(request));
        Assert.True((request with { Error = "StaleElement" }).ValidResponse(request));
    }
}
