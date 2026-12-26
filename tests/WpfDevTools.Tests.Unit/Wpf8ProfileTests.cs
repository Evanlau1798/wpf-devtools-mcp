using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public class Wpf8ProfileTests
{
    [Fact]
    public void RestrictedSdkHasAnExactHandshake()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new InspectionResponse(1, id, Mode: "wpf-sdk-net8", PropertyWatches: true),
            InspectionProtocol.Wpf8Hello(id));
        Assert.Equal(new InspectionResponse(1, id, Mode: "wpf-launch-net8", PropertyWatches: true),
            InspectionProtocol.Wpf8Hello(id, launch: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedWpf8WindowReportsReconnectWithoutGrantingExtraTools(bool reused)
    {
        var id = Guid.NewGuid();
        var expected = new InspectionResponse(1, id, Mode: "wpf-attach-net8",
            ReusedExistingHost: reused, PropertyWatches: true);
        Assert.Equal(expected, InspectionProtocol.Wpf8Hello(id, reuse: reused));
        Assert.Equal(expected with { CatalogBindings = true },
            InspectionProtocol.Wpf8Hello(id, reuse: reused, catalogBindings: true));
    }

    [Theory]
    [InlineData("summary", true)]
    [InlineData("inspect", true)]
    [InlineData("ping", true)]
    [InlineData("tree", true)]
    [InlineData("logical", true)]
    [InlineData("count", true)]
    [InlineData("watchProperty", true)]
    [InlineData("bindings", true)]
    [InlineData("validation", false)]
    [InlineData("updateBinding", false)]
    [InlineData("fields", false)]
    [InlineData("number", false)]
    [InlineData("binding", false)]
    [InlineData("metadata", false)]
    [InlineData("screenshot", false)]
    [InlineData("invalidateLayout", false)]
    [InlineData("executeCommand", false)]
    [InlineData("future", false)]
    public void OnlyVerifiedMethodsCrossThePipe(string method, bool allowed) =>
        Assert.Equal(allowed, InspectionProtocol.SupportsWpf8(method));
}
