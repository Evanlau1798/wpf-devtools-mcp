using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WinUiFocusRouteTests
{
    [Fact]
    public void FocusSupportRequiresBothInspectionSurfacesAndOnlyAppearsOnConnect()
    {
        var hello = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var reply = hello with { Session = Guid.NewGuid(), NamedElements = true, EventTracing = true, RegisteredHandlers = true };
        Assert.True(reply.ValidResponse(hello));
        var advertised = Field(reply, "focusRoutes", true);
        Assert.True(advertised.ValidResponse(hello));
        Assert.False((advertised with { EventTracing = null }).ValidResponse(hello));
        Assert.False((advertised with { RegisteredHandlers = null }).ValidResponse(hello));
        Assert.False(Field(reply, "focusRoutes", false).ValidResponse(hello));
        Assert.False(Field(hello, "focusRoutes", true).ValidRequest(false));
        var ping = hello with { Session = reply.Session, Method = "ping" };
        Assert.False(Field(ping, "focusRoutes", true).ValidResponse(ping));
    }

    [Theory]
    [InlineData("GettingFocus")]
    [InlineData("LosingFocus")]
    public void FocusTraceCarriesCancelAtEachObservationOnlyOnWinUi(string name)
    {
        var key = Guid.NewGuid().ToString("N");
        var query = new RouteRequest(name, null, "read", key, 0);
        Assert.True(query.SupportedBySdk());
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "traceRoute",
            Generation: 1, Trace: query);
        Assert.True(request.ValidRequest(false, elementsAvailable: true, tracingAvailable: true));
        var inventory = request with { Method = "registeredHandlers", Trace = null, RegisteredEvent = name };
        Assert.True(inventory.ValidRequest(false, elementsAvailable: true, registeredHandlers: true));
        Assert.False((query with { EventName = "GotFocus" }).SupportedBySdk());
        RouteVisit first = new(1, 1, 0, false), next = new(2, 2, 1, true);
        var route = new RouteReply("active", key, name, "Microsoft.UI.Xaml.UIElement", "Bubble", 3, 2,
            Visits: [first, next]);
        Assert.False(route.Valid(query, true));
        Assert.True(route.Valid(query, false));
        var seen = route with { Visits = [Field(first, "cancel", false), Field(next, "cancel", true)] };
        Assert.True(seen.Valid(query, true));
        Assert.False(seen.Valid(query, false));
        Assert.False((seen with { Strategy = "Tunnel" }).Valid(query, true));
        Assert.False((seen with { EventName = "Tapped" }).Valid(query with { EventName = "Tapped" }, true));
        Assert.False(JsonSerializer.SerializeToElement(first, PipeFrame.Options).TryGetProperty("cancel", out _));
    }

    private static T Field<T>(T record, string key, bool value)
    {
        var json = JsonSerializer.SerializeToNode(record, PipeFrame.Options)!.AsObject();
        json[key] = value;
        return json.Deserialize<T>(PipeFrame.Options)!;
    }
}
