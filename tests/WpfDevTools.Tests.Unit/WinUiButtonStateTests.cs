using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiButtonStateTests
{
    private static readonly WinUiMessage Query = new(1, 4, Guid.NewGuid(), Guid.NewGuid(), "buttonState", Generation: 3);

    private static JsonNode Data(WinUiMessage request) =>
        JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
    private static WinUiMessage Parse(JsonNode node) => node.Deserialize<WinUiMessage>(PipeFrame.Options)!;

    [Fact]
    public void ReadinessHasItsOwnCapabilityAndRequiresANamedElement()
    {
        var request = new WinUiMessage(1, 1, Query.Registration, Guid.Empty, "connect");
        var response = Data(request with { Session = Query.Session, NamedElements = true });
        Assert.True(Parse(response).ValidResponse(request));
        response["buttonState"] = true;
        Assert.True(Parse(response).ValidResponse(request));
        response["buttonState"] = false;
        Assert.False(Parse(response).ValidResponse(request));
        response["buttonState"] = true;
        response.AsObject().Remove("namedElements");
        Assert.False(Parse(response).ValidResponse(request));
        Assert.False(Query.ValidRequest(false, elementsAvailable: true));
        Assert.False(Query.ValidRequest(false, buttonState: true));
        Assert.True(Query.ValidRequest(false, elementsAvailable: true, buttonState: true));
        Assert.False((Query with { Duration = 1 }).ValidRequest(false, elementsAvailable: true, buttonState: true));
        Assert.True((Query with { Error = "Unsupported" }).ValidResponse(Query));
        Assert.True((Query with { Error = "StaleElement" }).ValidResponse(Query));
        Assert.False((Query with { Error = "Other" }).ValidResponse(Query));
    }

    [Fact]
    public void StateCannotCrossSelectionsOrImplyInput()
    {
        var node = Data(Query);
        node["button"] = JsonSerializer.SerializeToNode(new
        {
            isEnabled = true, isHitTestVisible = true, hitTestBlockedDepth = 2, focusState = "Unfocused",
            isTabStop = false, allowFocusOnInteraction = false, isPressed = false
        });
        var result = Parse(node);
        Assert.True(result.ValidResponse(Query));
        Assert.False(result.ValidResponse(Query with { Generation = 4 }));
        Assert.False(result.ValidResponse(Query with { Generation = 0 }));
        Assert.False(result.ValidResponse(Query with { SdkName = "Other" }));
        Assert.False((result with { Error = "StaleElement" }).ValidResponse(Query));
        Assert.False((result with { Method = "ping" }).ValidResponse(Query with { Method = "ping" }));
        Assert.False((result with { Status = "Clicked" }).ValidResponse(Query));
        Assert.False((result with { Session = Guid.NewGuid() }).ValidResponse(Query));
        var facts = node["button"]!;
        foreach (var value in new[]{-1,0,128})
        {
            facts["hitTestBlockedDepth"] = value;
            Assert.False(Parse(node).ValidResponse(Query));
        }
        facts["hitTestBlockedDepth"] = null;
        Assert.True(Parse(node).ValidResponse(Query));
        facts["isHitTestVisible"] = false;
        Assert.False(Parse(node).ValidResponse(Query));
        facts["hitTestBlockedDepth"] = 0;
        Assert.True(Parse(node).ValidResponse(Query));
        facts["focusState"] = "Clicked";
        Assert.False(Parse(node).ValidResponse(Query));
        facts["focusState"] = "Keyboard";
        foreach (var field in facts.AsObject().Select(pair => pair.Key).ToArray())
        {
            var clone = node.DeepClone();
            clone["button"]!.AsObject().Remove(field);
            Assert.Throws<JsonException>(() => Parse(clone));
        }
    }
}
