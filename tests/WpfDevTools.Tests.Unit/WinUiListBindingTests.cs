using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiListBindingTests
{
    [Fact]
    public void AListMustBeSelectedWithItsOwnCapabilityAndOnlyAdvertisedAtConnect()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var hello = connect with { Session = Guid.NewGuid(), NamedElements = true, DataInspection = true, ListBindings = true };
        Assert.True(hello.ValidResponse(connect));
        Assert.False((hello with { DataInspection = null }).ValidResponse(connect));
        Assert.False((hello with { ListBindings = false }).ValidResponse(connect));
        var pick = new WinUiMessage(1, 2, connect.Registration, hello.Session, "selectList", SdkName: "Options");
        Assert.False(pick.ValidRequest(false, elementsAvailable: true, dataAvailable: true));
        Assert.False(pick.ValidRequest(false, dataAvailable: true, listBindings: true));
        Assert.False(pick.ValidRequest(false, elementsAvailable: true, listBindings: true));
        Assert.True(pick.ValidRequest(false, elementsAvailable: true, dataAvailable: true, listBindings: true));
        var reply = pick with { SdkName = null, Generation = 3 };
        Assert.True(reply.ValidResponse(pick));
        Assert.False((reply with { ListBindings = true }).ValidResponse(pick));
        Assert.False((pick with { ListBindings = true }).ValidRequest(false, elementsAvailable: true,
            dataAvailable: true, listBindings: true));
    }

    [Theory]
    [InlineData("ItemsSource", true)]
    [InlineData("SelectedItem", true)]
    [InlineData("SelectedIndex", true)]
    [InlineData("Items", false)]
    [InlineData("SelectedItems", false)]
    [InlineData("SelectedValue", false)]
    [InlineData("Tag", false)]
    [InlineData("ListView.ItemsSource", false)]
    public void AListDescribesOneKnownBindingNeverAnItemOrUpdate(string property, bool supported)
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "binding",
            Generation: 3, PropertyName: property);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, dataAvailable: true, layoutBindings: true));
        Assert.Equal(supported, request.ValidRequest(false, elementsAvailable: true, dataAvailable: true, listBindings: true));
        if (!supported) return;
        var fact = new PublishedBinding(3, property, "Binding", "DataContext", "Values", "TwoWay", "SameAsContext", false);
        var reply = request with { Generation = null, PropertyName = null, Binding = fact };
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Binding = fact with { Update = BindingDirections.Create(false, true) } })
            .ValidResponse(request));
        Assert.False(reply.ValidResponse(request with { Generation = 4 }));
    }
}
