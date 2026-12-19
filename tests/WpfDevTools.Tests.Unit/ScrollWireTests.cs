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
    public void NestedReportsRequireOneMatchingOuterLayerAndConsistentUnits()
    {
        var begin = Last with { Outer = First };
        var end = Last with { Outer = Last };
        var moved = new ScrollReport("Scrolled", begin, end);
        Assert.False(moved.Valid());
        Assert.True(moved.Valid(nested: true));
        Assert.False((moved with { After = Last }).Valid(nested: true));
        Assert.False((moved with { After = Last with { Outer = First } }).Valid(nested: true));
        Assert.False((moved with { After = Last with { Outer = end } }).Valid(nested: true));
        Assert.False((moved with { After = Last with { Outer = Last with { OffsetUnit = "content" } } }).Valid(nested: true));
        var hiddenInner = First with { VerticalOffset = Last.VerticalOffset, Outer = First };
        Assert.False((moved with { Before = hiddenInner }).Valid(nested: true));
        Assert.False(InspectionProtocol.IsPassiveRead("nestedScroll"));
        Assert.True(InspectionProtocol.SupportsAttach("nestedScroll"));
    }

    [Fact]
    public void SdkNestedScrollRequiresBothLayersAndOnlyDipUnits()
    {
        var request = new WinUiMessage(1, 5, Guid.NewGuid(), Guid.NewGuid(), "nestedScroll", Generation: 2);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, scrollAvailable: true));
        var start = First with { Outer = First };
        var end = Last with { Outer = Last };
        var report = new ScrollReport("Scrolled", start, end);
        var reply = request with { Scroll = report };
        Assert.True(reply.ValidResponse(request));
        Assert.True(request.ValidRequest(false, elementsAvailable: true, scrollAvailable: true, nestedScrolling: true));
        Assert.False(request.ValidRequest(false, elementsAvailable: true, nestedScrolling: true));
        Assert.False(request.ValidRequest(false, scrollAvailable: true, nestedScrolling: true));
        Assert.False((request with { Generation = null }).ValidRequest(false, elementsAvailable: true,
            scrollAvailable: true, nestedScrolling: true));
        var hello = request with { Method = "connect", Session = Guid.Empty, Generation = null };
        var capabilities = hello with { Session = Guid.NewGuid(), NamedElements = true, Scrolling = true };
        Assert.True(capabilities.ValidResponse(hello));
        Assert.True((capabilities with { NestedScrolling = true }).ValidResponse(hello));
        Assert.False((capabilities with { NestedScrolling = false }).ValidResponse(hello));
        Assert.False((capabilities with { NestedScrolling = true, Scrolling = null }).ValidResponse(hello));
        Assert.False((reply with { NestedScrolling = true }).ValidResponse(request));
        Assert.False((reply with { Status = "Cleared" }).ValidResponse(request));
        Assert.False((reply with { Generation = 3 }).ValidResponse(request));
        Assert.False((reply with { Scroll = report with { After = Last } }).ValidResponse(request));
        var logical = report with
        {
            Before = First with { Outer = First with { OffsetUnit = "content" } },
            After = Last with { Outer = Last with { OffsetUnit = "content" } }
        };
        Assert.True(logical.Valid(nested: true));
        Assert.False((reply with { Scroll = logical }).ValidResponse(request));
        Assert.False((reply with { Scroll = report with { Before = First } }).ValidResponse(request));
        Assert.True((request with { Scroll = new("ScrollInterrupted") }).ValidResponse(request));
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
        var nested = new ScrollReport("Scrolled", First with { Outer = First }, Last with { Outer = Last });
        node["scroll"] = JsonSerializer.SerializeToNode(nested, PipeFrame.Options);
        Assert.False(Valid());
        node["scroll"] = JsonSerializer.SerializeToNode(new ScrollReport("Scrolled", First, Last), PipeFrame.Options);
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
