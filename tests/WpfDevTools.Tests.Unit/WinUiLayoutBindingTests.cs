using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiLayoutBindingTests
{
    [Fact]
    public void DynamicLayoutQueriesAreReadOnlyAndRequireWritableBuiltInIdentifiers()
    {
        foreach (var property in new[] { "Width", "FrameworkElement.Width", "Height", "MinHeight", "MaxWidth",
            "MinWidth", "MaxHeight", "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "Visibility",
            "UIElement.Opacity", "Orientation", "StackPanel.Orientation", "HorizontalAlignment", "VerticalAlignment" })
        {
            Assert.True(PublishedBinding.Supported(property));
            var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "binding",
                Generation: 3, PropertyName: property);
            var recorded = new PublishedBinding(3, property, "Binding", "Source", "Amount", "OneWay", "Other", true);
            var reply = request with { PropertyName = null, Generation = null, Binding = recorded };
            Assert.False(request.ValidRequest(false, elementsAvailable: true, dataAvailable: true, metadataAvailable: true));
            Assert.True(request.ValidRequest(false, elementsAvailable: true, dataAvailable: true, layoutBindings: true));
            Assert.False(request.ValidRequest(false, elementsAvailable: true, layoutBindings: true));
            Assert.False((request with { LayoutBindings = true }).ValidRequest(false, elementsAvailable: true,
                dataAvailable: true, layoutBindings: true));
            Assert.True(reply.ValidResponse(request));
            Assert.False(reply.ValidResponse(request with { PropertyName = "Text" }));
            Assert.False(reply.ValidResponse(request with { Generation = 4 }));
            Assert.False((reply with { Binding = recorded with { Update = BindingDirections.Create(false, true) } })
                .ValidResponse(request));
            Assert.True((reply with { Binding = new(3, property, "Unknown") }).ValidResponse(request));
        }

        foreach (var name in new[] { "ActualHeight", "FrameworkElement.ActualWidth", "width", "Panel.Width",
            "Row", "TextBox.Password", "Tag", "Grid.Row.Row", "StackPanel.HorizontalAlignment" })
            Assert.False(PublishedBinding.Supported(name));
    }
}
