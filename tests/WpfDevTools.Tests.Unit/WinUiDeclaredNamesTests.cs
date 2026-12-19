using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiDeclaredNamesTests
{
    [Fact]
    public void OnlyTheAdvertisedSelectedScopeCanReturnMatchingDeclaredNames()
    {
        var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "scope", Generation: 7);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, contentTrees: true));
        bool Allowed(WinUiMessage item) => item.ValidRequest(false, elementsAvailable: true, declaredNames: true);
        Assert.True(Allowed(request));
        Assert.True(Allowed(request with { SdkName = "Amount" }));
        Assert.False(Allowed(request with { SdkName = "Bad member" }));
        Assert.False(Allowed(request with { Generation = null }));
        Assert.False(Allowed(request with { Query = new() }));
        Assert.False(Allowed(request with { Duration = 1 }));
        object slot = new { name = "Amount", type = "TextBlock", instance = 0 };
        WinUiMessage Reply(params object[] rows)
        {
            var payload = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
            payload["declaredEntries"] = JsonSerializer.SerializeToNode(rows, PipeFrame.Options);
            return payload.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }
        var single = Reply(slot);
        Assert.True(single.ValidResponse(request));
        Assert.True(single.ValidResponse(request with { SdkName = "Amount" }));
        Assert.False(single.ValidResponse(request with { SdkName = "amount" }));
        Assert.True(Reply().ValidResponse(request with { SdkName = "Missing" }));
        Assert.False(Reply().ValidResponse(request));
        Assert.False((single with { Generation = 8 }).ValidResponse(request));
        Assert.False((single with { Status = "complete" }).ValidResponse(request));
        Assert.False((single with { Error = "ScopeUnavailable" }).ValidResponse(request));
        Assert.False((single with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
        Assert.False(Reply(slot, slot).ValidResponse(request));
        Assert.False(Reply(slot, new { name = "Other", type = "Button", instance = 0 }).ValidResponse(request));
        Assert.False(Reply(new { name = "secret value", type = "Button", instance = 0 }).ValidResponse(request));
        Assert.False(Reply(new { name = "Key", type = "Button", instance = 64 }).ValidResponse(request));
        Assert.False(Reply(new { name = "Key", type = "", instance = 1 }).ValidResponse(request));
        Assert.False(Reply(Enumerable.Range(0, 65).Select(i => (object)new
            { name = $"Row{i}", type = "Border", instance = i }).ToArray()).ValidResponse(request));
        Assert.True((request with { Error = "ScopeUnavailable" }).ValidResponse(request));
        Assert.True((request with { Error = "StaleElement" }).ValidResponse(request));
    }
}
