using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiCountWireTests
{
    [Fact]
    public void CountRequiresAnExplicitCapability()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var payload = JsonSerializer.SerializeToNode(connect with
        {
            Session = Guid.NewGuid(), NamedElements = true, VisualSubtrees = true
        }, PipeFrame.Options)!;
        payload["visualCounts"] = true;
        var reply = payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(reply.ValidResponse(connect));
        Assert.False((reply with { VisualSubtrees = null }).ValidResponse(connect));
        Assert.False((reply with { NamedElements = null }).ValidResponse(connect));
        Assert.False((reply with { Method = "ping" }).ValidResponse(connect with { Method = "ping", Session = reply.Session }));
    }

    [Theory]
    [InlineData("contentCount", null)]
    [InlineData("subtreeCount", 3L)]
    public void CountKeepsTheOriginalScope(string method, long? generation)
    {
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), method, Generation: generation);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, visualSubtrees: true));
        bool Valid(WinUiMessage value) => value.ValidRequest(false, elementsAvailable: true,
            visualSubtrees: true, visualCounts: true);
        Assert.True(Valid(request));
        Assert.False(Valid(request with { Generation = generation == null ? 1 : null }));
        Assert.False(Valid(request with { Generation = 0 }));
        Assert.False(Valid(request with { VisualTotal = 1 }));
        Assert.False(Valid(request with { VisualCounts = true }));
        Assert.False(Valid(request with { PropertyName = "Width" }));
        var payload = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
        payload["visualTotal"] = 12000;
        var reply = payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Error = "TreeLimit" }).ValidResponse(request));
        Assert.False((reply with { Generation = 4 }).ValidResponse(request));
        Assert.False((reply with { SdkName = "Other" }).ValidResponse(request));
        Assert.False((reply with { Registration = Guid.NewGuid() }).ValidResponse(request));
        foreach (int n in new[] { 0, -1, 12001 })
        {
            payload["visualTotal"] = n;
            Assert.False(payload.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(request));
        }
        Assert.True((request with { Error = "TreeLimit" }).ValidResponse(request));
        Assert.False((request with { Error = "NoData" }).ValidResponse(request));
        Assert.Equal(generation != null, (request with { Error = "StaleElement" }).ValidResponse(request));
    }
}
