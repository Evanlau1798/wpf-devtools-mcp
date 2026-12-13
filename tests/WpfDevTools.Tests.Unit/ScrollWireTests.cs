using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ScrollWireTests
{
    private static readonly ScrollPosition First = new(0, 0, 120, 90, new(10, 140, 35, 20), "dip");
    private static readonly ScrollPosition Last = new(0, 70, 120, 90, new(10, 70, 35, 20), "dip");

    [Fact]
    public void ReportsRequireFullContainmentAndAnOffsetChange()
    {
        var report = new ScrollReport("Scrolled", First, Last);
        Assert.True(report.Valid());
        Assert.False((report with { Before = Last }).Valid());
        Assert.False((report with { After = Last with { VerticalOffset = 0 } }).Valid());
        Assert.False((report with { After = Last with { OffsetUnit = "content" } }).Valid());
        Assert.False((report with { After = Last with { ViewportHeight = 89 } }).Valid());
        Assert.False((report with { Before = First with { ViewportHeight = double.NaN } }).Valid());
        Assert.False((report with { Status = "ScrollInterrupted" }).Valid());
        Assert.True(new ScrollReport("AlreadyVisible", Last, Last).Valid());
        Assert.False(new ScrollReport("AlreadyVisible", First, First).Valid());
    }

    [Fact]
    public void SdkChecksScopeAndRejectsFieldsFromOtherOperations()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "scroll", Generation: 2);
        Assert.False(request.ValidRequest(false, elementsAvailable: true));
        Assert.True(request.ValidRequest(false, elementsAvailable: true, scrollAvailable: true));
        Assert.False((request with { Generation = null }).ValidRequest(false, elementsAvailable: true, scrollAvailable: true));
        Assert.False((request with { Duration = 1 }).ValidRequest(false, elementsAvailable: true, scrollAvailable: true));
        Assert.False((request with { Scrolling = true }).ValidRequest(false, elementsAvailable: true, scrollAvailable: true));
        Assert.False(request.ValidResponse(request));
        var node = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
        node["scroll"] = JsonSerializer.SerializeToNode(new ScrollReport("Scrolled", First, Last), PipeFrame.Options);
        bool Valid() => node.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(request);
        Assert.True(Valid());
        node["generation"] = 1;
        Assert.False(Valid());
        node["generation"] = 2;
        node["status"] = "Cleared";
        Assert.False(Valid());
        node["status"] = null;
        node["scrolling"] = true;
        Assert.False(Valid());
        node["scrolling"] = null;
        Assert.True(Valid());
        node["scroll"]!["before"]!["offsetUnit"] = "content";
        node["scroll"]!["after"]!["offsetUnit"] = "content";
        Assert.False(Valid());
    }
}
