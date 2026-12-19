using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiRegisteredHandlerTests
{
    [Fact]
    public void DeclarationsAreNegotiatedAndNeverBecomeSyntheticDispatch()
    {
        var request = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var response = request with { NamedElements = true, Session = Guid.NewGuid() };
        var hello = JsonSerializer.SerializeToNode(response, PipeFrame.Options)!;
        hello["registeredHandlers"] = true;
        var reported = hello.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(reported.ValidResponse(request));
        Assert.False((reported with { NamedElements = null }).ValidResponse(request));
        hello["registeredHandlers"] = false;
        Assert.False(hello.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(request));
    }

    [Fact]
    public void InventoryUsesTheSameEventAndGenerationWithStrictLimits()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "registeredHandlers", Generation: 23)
            { RegisteredEvent = "KeyDown" };
        bool Accept(WinUiMessage message) =>
            message.ValidRequest(false, elementsAvailable: true, registeredHandlers: true);
        Assert.True(Accept(request));
        Assert.False(request.ValidRequest(false, elementsAvailable: true));
        Assert.False(request.ValidRequest(false, registeredHandlers: true));
        Assert.False(Accept(request with { RegisteredEvent = "Unknown" }));
        Assert.False(Accept(request with { Generation = 0 }));
        Assert.False(Accept(request with { PropertyName = "Width" }));
        Assert.False(Accept(request with { Method = "clearElement", Generation = null }));
        Assert.False(Accept(request with { HandlerEntries = [] }));
        Assert.False(request.ValidResponse(request));
        var reply = request with { HandlerEntries = [new("Probe", true)] };
        Assert.True(reply.ValidResponse(request));
        Assert.True((reply with { HandlerEntries = [] }).ValidResponse(request));
        Assert.True((request with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((reply with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((reply with { RegisteredEvent = "KeyUp" }).ValidResponse(request));
        Assert.False((reply with { Generation = 24 }).ValidResponse(request));
        Assert.False((reply with { Status = "Raised" }).ValidResponse(request));
        Assert.False((reply with { HandlerEntries = [null!] }).ValidResponse(request));
        Assert.False((reply with { HandlerEntries = [new("A B", true)] }).ValidResponse(request));
        Assert.False((reply with { HandlerEntries = [new("A", false), new("A", true)] }).ValidResponse(request));
        var limit = Enumerable.Range(1, 49).Select(i => new HandlerEntry("A" + i, true)).ToArray();
        Assert.False((reply with { HandlerEntries = limit }).ValidResponse(request));
        Assert.True((reply with { HandlerEntries = limit[..48] }).ValidResponse(request));
        var shape = JsonSerializer.SerializeToNode(reply, PipeFrame.Options)!;
        Assert.True(shape["handlerEntries"]![0]!.AsObject().Remove("handledEventsToo"));
        Assert.Throws<JsonException>(() => shape.Deserialize<WinUiMessage>(PipeFrame.Options));
    }
}
