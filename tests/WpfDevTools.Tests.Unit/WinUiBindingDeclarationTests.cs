using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiBindingDeclarationTests
{
    [Fact]
    public void MetadataCanOnlyDescribeTheCurrentContextAndAReachableDeclaredPath()
    {
        var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "binding",
            Generation: 3, PropertyName: "Text");
        var expression = new PublishedBinding(3, "Text", "Binding", "DataContext", "Row.Amount",
            "OneWay", "SameAsContext", false);
        var prior = request with { Generation = null, PropertyName = null, Binding = expression };
        Assert.True(prior.ValidResponse(request));
        Assert.DoesNotContain("clrPath", JsonSerializer.Serialize(prior, PipeFrame.Options));

        WinUiMessage Wire(bool?[]? flags, PublishedBinding? binding = null)
        {
            var message = JsonSerializer.SerializeToNode(prior with { Binding = binding ?? expression }, PipeFrame.Options)!;
            message["binding"]!["clrPath"] = JsonSerializer.SerializeToNode(new { publicGetters = flags });
            return message.Deserialize<WinUiMessage>(PipeFrame.Options)!;
        }

        Assert.True(Wire([true, true]).ValidResponse(request));
        Assert.True(Wire([true, false]).ValidResponse(request));
        Assert.True(Wire([true, null]).ValidResponse(request));
        Assert.True(Wire([false, null]).ValidResponse(request));
        Assert.False(Wire([true, false]).ValidResponse(request with { Generation = 9 }));
        Assert.False(Wire([false, true]).ValidResponse(request));
        Assert.False(Wire([false, false]).ValidResponse(request));
        Assert.False(Wire([null, true]).ValidResponse(request));
        Assert.False(Wire([null, null]).ValidResponse(request));
        Assert.Throws<JsonException>(() => Wire(null));
        Assert.False(new WinUiClrPath(null!).Valid("Row.Amount"));
        Assert.False(Wire([]).ValidResponse(request));
        Assert.False(Wire([true]).ValidResponse(request));
        Assert.False(Wire([true, true, true]).ValidResponse(request));
        Assert.False(Wire([true, true], expression with { Item = "Other" }).ValidResponse(request));
        Assert.False(Wire([true, true], expression with { SourceKind = "Source" }).ValidResponse(request));
        Assert.False(Wire([true, true], expression with { Path = null }).ValidResponse(request));
        Assert.False(Wire([true], new PublishedBinding(3, "Text", "Unknown")).ValidResponse(request));
        Assert.False(Wire(Enumerable.Repeat<bool?>(true, 17).ToArray(),
            expression with { Path = string.Join(".", Enumerable.Repeat("X", 17)) }).ValidResponse(request));
    }
}
