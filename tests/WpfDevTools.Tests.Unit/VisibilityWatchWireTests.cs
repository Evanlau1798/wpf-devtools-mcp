using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class VisibilityWatchWireTests
{
    private const string Id = "1cf85e564f0549ec89033caf00388cf6";

    [Theory]
    [InlineData("\"Collapsed\"", true, true)]
    [InlineData("\"Hidden\"", true, false)]
    [InlineData("\"Visible\"", false, false)]
    [InlineData("\"collapsed\"", false, false)]
    [InlineData("\"NaN\"", false, false)]
    [InlineData("1", false, false)]
    [InlineData("true", false, false)]
    [InlineData("null", false, false)]
    [InlineData("{}", false, false)]
    public void VisibilityHistoryRequiresAnExactSupportedTransition(string wireValue, bool wpf, bool winUi)
    {
        var watch = new WatchRequest("Visibility", "read", Id, 0);
        var message = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "watchProperty",
            Generation: 1, Watch: watch);
        var json = $$"""
            {"status":"active","subscriptionId":"{{Id}}","propertyName":"Visibility","initial":"Visible",
            "elapsedMs":25,"lastSequence":1,"missed":0,"changes":[{"sequence":1,"elapsedMs":8,"value":{{wireValue}}}]}
            """;
        bool wpfValid = false, winUiValid = false;
        try
        {
            var history = JsonSerializer.Deserialize<WatchReply>(json, PipeFrame.Options);
            wpfValid = history?.Valid(watch) == true;
            winUiValid = (message with { Watch = null, History = history }).ValidResponse(message);
        }
        catch (JsonException) when (!wpf && !winUi) { }
        Assert.Equal(wpf, wpfValid);
        Assert.Equal(winUi, winUiValid);
    }

    [Fact]
    public void VisibilityCapabilityBelongsToTheHandshakeAndRequiresPropertyWatches()
    {
        var connect = new WinUiMessage(1, 1, Guid.NewGuid(), Guid.Empty, "connect");
        var hello = connect with { Session = Guid.NewGuid(), NamedElements = true, PropertyWatches = true };
        Assert.True(hello.ValidResponse(connect));
        Assert.True((hello with { VisibilityWatches = true }).ValidResponse(connect));
        Assert.False((hello with { VisibilityWatches = false }).ValidResponse(connect));
        Assert.False((hello with { VisibilityWatches = true, PropertyWatches = null }).ValidResponse(connect));

        var watch = connect with { Id = 2, Session = hello.Session, Method = "watchProperty",
            Generation = 1, Watch = new("Visibility", "start", null, 0) };
        Assert.True(watch.ValidRequest(false, elementsAvailable: true, watchesAvailable: true, visibilityWatches: true));
        Assert.False(watch.ValidRequest(false, elementsAvailable: true, watchesAvailable: true));
        Assert.False((watch with { VisibilityWatches = true }).ValidRequest(false,
            elementsAvailable: true, watchesAvailable: true, visibilityWatches: true));
        var reply = watch with { Watch = null, History = new("started", Id, "Visibility",
            new WatchValue(Visibility: "Visible"), Changes: []) };
        Assert.True(reply.ValidResponse(watch));
        Assert.False((reply with { VisibilityWatches = true }).ValidResponse(watch));
    }

    [Fact]
    public void VisibilityHistoryKeepsTransitionBoundariesAfterOverflow()
    {
        var request = new WatchRequest("Visibility", "start", null, 0);
        var history = new WatchHistory(request, new WatchValue(Visibility: "Visible"));
        Assert.True(history.Started().Valid(request));
        Assert.False(history.Record(false));
        Assert.False(history.Record("visible"));
        Assert.False(history.Record(0.0));
        for (int i = 0; i < 35; i++)
        {
            Assert.True(history.Record("Collapsed"));
            Assert.True(history.Record("Collapsed"));
            Assert.True(history.Record("Visible"));
        }
        var read = request with { Action = "read", SubscriptionId = history.Started().SubscriptionId, AfterSequence = 1 };
        var result = history.Read(read);
        Assert.True(result.Valid(read));
        Assert.Equal(5, result.Missed);
        Assert.Equal(70, result.LastSequence);
        Assert.Equal(64, result.Changes!.Length);
        Assert.Equal("Collapsed", result.Changes[0].Value.Visibility);
        Assert.Equal("Visible", result.Changes[^1].Value.Visibility);
        result.Changes[1] = result.Changes[1] with { Value = result.Changes[0].Value };
        Assert.False(result.Valid(read));
    }
}
