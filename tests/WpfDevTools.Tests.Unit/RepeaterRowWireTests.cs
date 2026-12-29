using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class RepeaterRowWireTests
{
    [Fact]
    public void HelloAdvertisesRowsOnlyWithNamedVisualSubtrees()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var payload = JsonSerializer.SerializeToNode(connect with
        {
            Session = Guid.NewGuid(), NamedElements = true, VisualSubtrees = true
        }, PipeFrame.Options)!;
        payload["repeaterVisualRows"] = true;
        var hello = Parse(payload);
        Assert.True(hello.ValidResponse(connect));
        Assert.False((hello with { NamedElements = null }).ValidResponse(connect));
        Assert.False((hello with { VisualSubtrees = null }).ValidResponse(connect));
        Assert.False((hello with { Method = "ping" }).ValidResponse(connect with
            { Method = "ping", Session = hello.Session }));
        payload["repeaterVisualRows"] = false;
        Assert.False(Parse(payload).ValidResponse(connect));
    }

    [Fact]
    public void ARowReplyIssuesOnlyAGeneration()
    {
        var payload = JsonSerializer.SerializeToNode(new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(),
            "selectRepeaterRow", SdkName: "Orders"), PipeFrame.Options)!;
        payload["realizedIndex"] = 0;
        var request = Parse(payload);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, visualSubtrees: true));
        payload.AsObject().Remove("sdkName");
        payload.AsObject().Remove("realizedIndex");
        payload["generation"] = 3;
        var reply = Parse(payload);
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { SdkName = "Orders" }).ValidResponse(request));
        Assert.False((reply with { Generation = 0 }).ValidResponse(request));
        Assert.False((reply with { Error = "FieldNotFound" }).ValidResponse(request));
        Assert.True((reply with { Generation = null, Error = "FieldNotFound" }).ValidResponse(request));
        Assert.True((reply with { Generation = null, Error = "AmbiguousElement" }).ValidResponse(request));
    }

    [Fact]
    public void OnlyTheDedicatedSelectorOffersAnIndex()
    {
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "selectRepeaterRow",
            SdkName: "Orders") { RealizedIndex = 0 };
        bool Valid(WinUiMessage value) => value.ValidRequest(false, elementsAvailable: true,
            visualSubtrees: true, repeaterVisualRows: true);

        Assert.True(Valid(request));
        Assert.False(Valid(request with { RealizedIndex = null }));
        Assert.False(Valid(request with { RealizedIndex = -1 }));
        Assert.False(Valid(request with { SdkName = "" }));
        Assert.False(Valid(request with { RootKey = "Panel" }));
        Assert.False(Valid(request with { ValidationKey = "Amount" }));
        Assert.False(Valid(request with { Generation = 1 }));
        Assert.False(Valid(request with { Method = "selectElement" }));
        Assert.False(Valid(request with { Method = "selectList" }));
        Assert.False(Valid(request with { Method = "visual", SdkName = null, Generation = 1, Query = new() }));
        Assert.False((request with { RealizedIndex = null, Generation = 1 }).ValidResponse(request));
    }

    private static WinUiMessage Parse(JsonNode payload) => payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
}
