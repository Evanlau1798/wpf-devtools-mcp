using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiTemplateTests
{
    [Theory]
    [InlineData("ItemsView", "ScrollView", "ItemsView.ScrollView")]
    [InlineData("ScrollView", "ScrollPresenter", "ScrollView.ScrollPresenter")]
    public void AFrameworkPartMustBeTheExpectedRoot(string owner, string type, string property)
    {
        var root = new WinUiPart(Guid.NewGuid(), null, type, "PART_" + type, property);
        var report = new WinUiTemplate(owner, [root], 1);
        Assert.True(report.Valid());
        Assert.False((report with { OwnerType = "Button" }).Valid());
        Assert.False((report with { Nodes = [root with { Name = "Different" }] }).Valid());
        Assert.False((report with { Nodes = [root with { Type = "Grid" }] }).Valid());
        var grid = new WinUiPart(Guid.NewGuid(), null, "Grid", null, "FrameworkElement.Width");
        Assert.False((report with { Nodes = [grid, root with { ParentIndex = 0 }] }).Valid());
    }

    [Fact]
    public void ATemplateNeedsAnOrderedRootedSetOfDistinctOwnerWitnesses()
    {
        var request = new WinUiMessage(1, 8, Guid.NewGuid(), Guid.NewGuid(), "template", Generation: 7);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, dataAvailable: true));
        bool Allowed(WinUiMessage item) => item.ValidRequest(false, elementsAvailable: true, templateBindings: true);
        Assert.True(Allowed(request));
        Assert.False(Allowed(request with { Duration = 1 }));
        Assert.False(Allowed(request with { PropertyName = "Width" }));
        Assert.False(Allowed(request with { TemplateBindings = true }));
        Assert.False(Allowed(request with { Generation = 0 }));
        object Node(Guid instance, int? parentIndex, string evidenceProperty = "FrameworkElement.Width", string name = "PART_A") =>
            new { instance, parentIndex, type = "Grid", name, evidenceProperty };
        WinUiMessage Reply(int skippedBranches, params object[] nodes)
        {
            var message = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
            message["templateParts"] = JsonSerializer.SerializeToNode(new
                { ownerType = "Button", nodes, skippedBranches }, PipeFrame.Options);
            return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var ok = Reply(1, Node(a, null), Node(b, 0, "UIElement.Opacity", "B"));
        Assert.True(ok.ValidResponse(request));
        Assert.False(Reply(-1, Node(a, null)).ValidResponse(request));
        Assert.False(Reply(0).ValidResponse(request));
        Assert.False(Reply(0, [null!]).ValidResponse(request));
        Assert.False(Reply(0, Node(Guid.Empty, null)).ValidResponse(request));
        Assert.False(Reply(0, Node(a, null), Node(a, 0)).ValidResponse(request));
        Assert.False(Reply(0, Node(a, 0)).ValidResponse(request));
        Assert.False(Reply(0, Node(a, null), Node(b, null)).ValidResponse(request));
        Assert.False(Reply(0, Node(a, null), Node(b, 1)).ValidResponse(request));
        Assert.False(Reply(0, Node(a, null, "Text")).ValidResponse(request));
        Assert.False(Reply(0, Node(a, null, name: "not a name")).ValidResponse(request));
        var limit = Enumerable.Range(0, 256).Select(i => Node(Guid.NewGuid(), i == 0 ? null : 0)).ToArray();
        Assert.True(Reply(0, limit).ValidResponse(request));
        Assert.False(Reply(1, limit).ValidResponse(request));
        Assert.False(Reply(0, [.. limit, Node(b, 0)]).ValidResponse(request));
        Assert.False((ok with { Generation = 8 }).ValidResponse(request));
        Assert.False((ok with { Error = "StaleElement" }).ValidResponse(request));
        Assert.False((ok with { Method = "ping" }).ValidResponse(request with { Method = "ping" }));
        Assert.True((request with { Error = "TemplateUnavailable" }).ValidResponse(request));
    }
}
