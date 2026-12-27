using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiThicknessTests
{
    [Fact]
    public void ThicknessQueriesRequireNegotiationAndOneSelectedElement()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var hello = connect with { Session = Guid.NewGuid(), ThicknessProperties = true, NamedElements = true,
            PropertyMetadata = true, LayoutValues = true, DataInspection = true, LayoutBindings = true };
        Assert.True(hello.ValidResponse(connect));
        Assert.False((hello with { LayoutValues = null }).ValidResponse(connect));
        Assert.False((hello with { ThicknessProperties = false }).ValidResponse(connect));
        var query = new WinUiMessage(1, 2, hello.Registration, hello.Session, "metadata",
            Generation: 1, PropertyName: "Grid.Padding");
        bool Allowed(WinUiMessage request, bool edges) => request.ValidRequest(false, elementsAvailable: true,
            dataAvailable: true, layoutBindings: true, metadataAvailable: true, layoutValues: true,
            booleanProperties: true, thicknessProperties: edges, visualSubtrees: true, bindingSubtrees: true);
        foreach (string operation in new[] { "metadata", "layoutValue", "binding" })
        {
            var request = query with { Method = operation };
            Assert.False(Allowed(request, false));
            Assert.True(Allowed(request, true));
            Assert.False(Allowed(request with { Generation = null }, true));
            Assert.False(Allowed(request with { ThicknessProperties = true }, true));
            Assert.False(Allowed(request with { PropertyName = "Padding" }, true));
        }
        Assert.False(Allowed(query with { Method = "bindingTree" }, true));
    }

    [Fact]
    public void EdgesAreFourFiniteNumbersAndGridEdgesAreNotAttached()
    {
        var edges = JsonSerializer.SerializeToElement(new[] { -1.25, 2.5, 3, 4.75 });
        var report = new WinUiDefinition("Grid", "Grid.Padding", edges);
        Assert.True(report.Valid("Grid.Padding"));
        Assert.False(report.Attached);
        Assert.False(report.Valid("Padding"));
        Assert.False(report.Valid("Border.Padding"));
        Assert.Equal("Thickness", report.PropertyType);
        Assert.True((report with { QualifiedName = "FrameworkElement.Margin" }).Valid("Margin"));
        Assert.Null(WinUiDefinition.Canonical("Button.Padding"));
        Assert.False(WinUiDefinition.Writable("Grid.Padding"));
        var value = new WinUiLayoutValue("Grid", "Grid.Padding", edges, edges, "Present", "Observed");
        Assert.True(value.Valid("Grid.Padding"));
        foreach (var json in new[] { "null", "3", "{}", "[1,2,3]", "[1,2,3,4,5]", "[1,2,3,1e400]", "[1,2,3,\"4\"]" })
        {
            var invalid = JsonSerializer.Deserialize<JsonElement>(json);
            Assert.False((report with { DefaultValue = invalid }).Valid("Grid.Padding"));
            Assert.False((value with { AnimationBase = invalid }).Valid("Grid.Padding"));
            Assert.False((value with { Value = invalid }).Valid("Grid.Padding"));
        }
    }
}
