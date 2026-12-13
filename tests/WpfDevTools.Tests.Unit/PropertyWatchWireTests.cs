using System.IO;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class PropertyWatchWireTests
{
    private static readonly string Id = Guid.NewGuid().ToString("N");

    [Fact]
    public void WatchReplyMustDescribeTheRequestedSequenceAndNumericDomain()
    {
        var request = new WatchRequest("Width", "read", Id, 4);
        var valid = new WatchReply("active", Id, "Width", double.NaN, 9, 6, 0,
            [new WatchChange(5, 2, 120), new WatchChange(6, 9, 130)]);
        Assert.True(valid.Valid(request));
        Assert.False((valid with { SubscriptionId = Guid.NewGuid().ToString("N") }).Valid(request));
        Assert.False((valid with { PropertyName = "Height" }).Valid(request));
        Assert.False((valid with { LastSequence = 7 }).Valid(request));
        Assert.False((valid with { Status = "stopped" }).Valid(request));
        Assert.False((valid with { Missed = 1 }).Valid(request));
        Assert.False((valid with { Changes = null }).Valid(request));
        Assert.False((valid with { Initial = double.PositiveInfinity }).Valid(request));
        Assert.False((valid with { Changes = [new(5, 0, 125), new(6, 0, -25)] }).Valid(request));
        Assert.False((valid with { Changes = [new(5, 0, 125), new(5, 0, 125)] }).Valid(request));
        Assert.False((valid with { Changes = [new(5, 2, 123), new(6, 0, 125)] }).Valid(request));
        Assert.False((valid with { Changes = [new(5, 2, 123), new(6, 10, 125)] }).Valid(request));
        Assert.False((valid with { Changes = [new(5, 2, 123), null!] }).Valid(request));
        Assert.False((valid with { ElapsedMs = 60_000 }).Valid(request));
        Assert.False((valid with { Status = "StaleElement" }).Valid(request));
        Assert.False(new WatchReply("StaleSubscription", Changes: []).Valid(request));
        Assert.True(new WatchReply("StaleSubscription").Valid(request));
    }

    [Fact]
    public void WatchHandshakeRejectsCrossedFieldsAndOlderProviders()
    {
        var request = new WatchRequest("Height", "stop", Id, 0);
        var message = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "watchProperty",
            Generation: 1, Watch: request);
        bool Valid(WinUiMessage m) => m.ValidRequest(false, elementsAvailable: true, watchesAvailable: true);
        Assert.True(Valid(message));
        Assert.False(message.ValidRequest(false, elementsAvailable: true));
        Assert.False(Valid(message with { Duration = 2 }));
        Assert.False(Valid(message with { Method = "ping", Generation = null }));
        Assert.False(Valid(message with { Watch = request with { PropertyName = "Name" } }));
        var result = message with { Watch = null, History = new("stopped", Id, "Height", 25, 34, Changes: []) };
        Assert.True(result.ValidResponse(message));
        Assert.False((result with { Session = Guid.NewGuid() }).ValidResponse(message));
        Assert.False((result with { Generation = 2 }).ValidResponse(message));
        Assert.False((result with { Status = "Requested" }).ValidResponse(message));
        Assert.False((result with { Error = "StaleElement" }).ValidResponse(message));
        Assert.False((result with { PropertyWatches = true }).ValidResponse(message));
        Assert.False((result with { Watch = request }).ValidResponse(message));
        Assert.False((result with { History = null }).ValidResponse(message));
    }

    [Fact]
    public async Task WatchCodecPreservesAutoAndPositiveInfinityAndRejectsInconsistentLimits()
    {
        var request = new WatchRequest("MaxHeight", "read", Id, 0);
        var reply = new WatchReply("active", Id, "MaxHeight", double.PositiveInfinity, 20, 2, 0,
            [new(1, 2, 200), new(2, 7, double.PositiveInfinity)]);
        using var stream = new MemoryStream();
        await InspectionProtocol.WriteAsync(stream, reply, default);
        stream.Position = 0;
        var copy = await InspectionProtocol.ReadAsync<WatchReply>(stream, default);
        Assert.True(copy.Valid(request));
        Assert.False((copy with { Initial = double.NaN }).Valid(request));
        Assert.False((copy with { Initial = double.NegativeInfinity }).Valid(request));
        Assert.True((copy with { PropertyName = "Height", Initial = double.NaN, Changes = [new(1, 0, double.NaN)],
            LastSequence = 1 }).Valid(request with { PropertyName = "Height" }));
        Assert.False(copy.Valid(request with { AfterSequence = long.MaxValue }));
    }
}
