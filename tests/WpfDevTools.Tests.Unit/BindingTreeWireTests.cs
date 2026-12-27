using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class BindingTreeWireTests
{
    [Fact]
    public void BindingSubtreeNegotiationRequiresDataAndVisualAccess()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var hello = JsonSerializer.SerializeToNode(connect with { Session = Guid.NewGuid(), NamedElements = true,
            VisualSubtrees = true, DataInspection = true }, PipeFrame.Options)!;
        hello["bindingSubtrees"] = true;
        var reply = hello.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(reply.ValidResponse(connect));
        Assert.False((reply with { DataInspection = null }).ValidResponse(connect));
        Assert.False((reply with { VisualSubtrees = null }).ValidResponse(connect));
        Assert.False((reply with { Method = "ping" }).ValidResponse(connect with { Method = "ping", Session = reply.Session }));
    }

    [Fact]
    public void BindingSubtreeOnlyAcceptsMatchingReadOnlyExpressions()
    {
        var query = new WinUiMessage(1, 4, Guid.NewGuid(), Guid.NewGuid(), "bindingTree",
            Generation: 5, PropertyName: "Text");
        Assert.False(query.ValidRequest(false, elementsAvailable: true, dataAvailable: true, visualSubtrees: true));
        var response = JsonSerializer.SerializeToNode(query, PipeFrame.Options)!;
        response["bindingTree"] = JsonNode.Parse("""
            {"visited":4,"skippedBranches":1,"unknown":1,"bindings":[
            {"index":1,"depth":1,"type":"TextBlock","name":"Caption","fact":{
                "generation":5,"propertyName":"Text","kind":"Binding","path":"Text","sourceKind":"Source",
                "mode":"OneWay","item":"Other","hasConverter":false}}]}
            """);
        var result = response.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        Assert.True(result.ValidResponse(query));
        Assert.False(result.ValidResponse(query with { Generation = 4 }));
        Assert.False((result with { Error = "StaleElement" }).ValidResponse(query));
        Assert.False((result with { Duration = 3 }).ValidResponse(query));
        var tree = response["bindingTree"]!;
        bool Valid() => response.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(query);
        var row = tree["bindings"]![0]!;
        row["index"] = 4;
        Assert.False(Valid());
        row["index"] = 1;
        tree["unknown"] = int.MaxValue;
        Assert.False(Valid());
        tree["unknown"] = 1;
        row["fact"]!["propertyName"] = "Width";
        Assert.False(Valid());
        row["fact"]!["propertyName"] = "Text";
        tree["bindings"]!.AsArray().Add(row.DeepClone());
        Assert.False(Valid());
    }
}
