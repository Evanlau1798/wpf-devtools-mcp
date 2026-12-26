using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ContentTreeWireTests
{
    [Fact]
    public void SdkVisualsAreBoundToOneSelectionAndNeverIssueDescendantIds()
    {
        var request = new WinUiMessage(1, 5, Guid.NewGuid(), Guid.NewGuid(), "visual",
            Generation: 3, Query: new TreeQuery(PageSize: 2));
        Assert.False(request.ValidRequest(false, elementsAvailable: true, contentTrees: true));
        TreeNode root = new(0, null, 0, "Border", null, "Row", 1, new("Visual", null, null, null));
        TreeNode child = new(1, 0, 1, "TextBox", null, Relation: new("Visual", null, null, "Protected"));
        TreePage page = new(Guid.NewGuid().ToString("N"), "element", 2, 2, 2, false, null, [root, child], 1);
        WinUiMessage Reply(TreePage value) => request with { Query = null, Tree = new(value) };
        bool Valid(TreeNode second) => Reply(page with { Nodes = [root, second] }).ValidResponse(request);

        Assert.True(Valid(child));
        Assert.False(Valid(child with { Name = "Private" }));
        Assert.False(Valid(child with { ElementId = Guid.NewGuid().ToString("N") }));
        Assert.False(Valid(child with { Relation = new("Logical", null, null, null) }));
        Assert.False(Valid(child with { Relation = new("Visual", "Both", 0, null) }));
        Assert.False(Valid(child with { Relation = null }));
        Assert.False(Valid(child with { ParentIndex = null, Depth = 0 }));
        Assert.False((Reply(page) with { Generation = 4 }).ValidResponse(request));
        Assert.False((Reply(page) with { Duration = 5 }).ValidResponse(request));
        Assert.False(Reply(page).ValidResponse(request with { Query = new(CompareVisual: false) }));
    }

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
