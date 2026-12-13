using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ContentTreeWireTests
{
    [Fact]
    public void LogicalTreeChecksTheSelectionAndBlocksMixedOrAddressableNodes()
    {
        var initial = new WinUiMessage(1, 5, Guid.NewGuid(), Guid.NewGuid(), "logical", Generation: 3);
        var node = JsonSerializer.SerializeToNode(initial, PipeFrame.Options)!;
        var request = new TreeQuery(CompareVisual: true);
        node["query"] = JsonSerializer.SerializeToNode(request, PipeFrame.Options);
        var incoming = node.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.False(incoming.ValidRequest(false, elementsAvailable: true));
        Assert.True(incoming.ValidRequest(false, elementsAvailable: true, contentTrees: true));
        Assert.False((incoming with { Generation = null }).ValidRequest(false, elementsAvailable: true, contentTrees: true));
        Assert.False((incoming with { Duration = 2 }).ValidRequest(false, elementsAvailable: true, contentTrees: true));
        var relation = new TreeRelation("Logical", "Both", 1, null);
        TreeNode first = new(0, null, 0, "Border", null, "Target", 0, relation);
        TreeNode second = first with { Index = 1, Relation = new("Visual", "Both", 0, null) };
        TreePage page = new(Guid.NewGuid().ToString("N"), "element", 2, 2, 2, false, null, [first, second]);
        bool Valid(TreePage value)
        {
            node["tree"] = JsonSerializer.SerializeToNode(new TreeResult(value), PipeFrame.Options);
            return node.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(incoming);
        }
        node["query"] = null;
        Assert.True(Valid(page));
        Assert.False(Valid(page with { RootKind = "window" }));
        Assert.False(Valid(page with { Nodes = [first with { ElementId = Guid.NewGuid().ToString("N") }, second] }));
        Assert.False(Valid(page with { Nodes = [first with { Relation = null }, second] }));
        Assert.False(Valid(page with { Nodes = [first with { Relation = relation with { OtherIndex = 9 } }, second] }));
        Assert.False(Valid(page with { Nodes = [first with { Relation = new("Logical", "Unknown", null, "Protected") }, second] }));
        node["generation"] = 4;
        Assert.False(Valid(page));
        node["generation"] = 3;
        node["duration"] = 50;
        Assert.False(Valid(page));
    }
}
