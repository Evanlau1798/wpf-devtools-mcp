using System.Text.Json;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class RetentionWireTests
{
    [Fact]
    public void RoundTripIncludesOnlyTheRequestedCohortAndAggregates()
    {
        string elementId = Guid.NewGuid().ToString("N"), observationId = Guid.NewGuid().ToString("N");
        var request = new
        {
            id = 2, method = "retention", targetId = Guid.NewGuid(), elementId,
            retention = new { action = "read", propertyName = "Width", threshold = 1, observationId }
        };
        var reply = new
        {
            id = 2, request.targetId,
            retention = new
            {
                status = "active", observationId, propertyName = "Width", threshold = 1,
                evidence = new
                {
                    samples = 3, distinct = 2, ended = 1, collected = 0, pending = 0, surviving = 1,
                    associated = 1, expressions = 0, skipped = 0, elapsedMs = 650,
                    finding = "potential", candidates = new[] { 1 }
                }
            }
        };
        RoundTrip<InspectionRequest>(request);
        RoundTrip<InspectionResponse>(reply);
    }

    [Fact]
    public void RejectsReplayedMissingOrImpossibleEvidence()
    {
        var id = Guid.NewGuid().ToString("N");
        var request = new RetentionRequest("read", "Width", 1, id);
        var data = new RetentionEvidence(5, 3, 2, 0, 0, 2, 1, 0, 0, 20, "potential", [2]);
        var reply = new RetentionReply("active", id, "Width", 1, data);
        Assert.True(request.Valid() && reply.Valid(request));
        Assert.False((request with { Threshold = 513 }).Valid());
        Assert.False((request with { Threshold = 0 }).Valid());
        Assert.False((request with { Action = "start" }).Valid());
        Assert.False((request with { ObservationId = null }).Valid());
        Assert.False((request with { PropertyName = "Password" }).Valid());
        Assert.False(reply.Valid(request with { ObservationId = Guid.NewGuid().ToString("N") }));
        Assert.False(reply.Valid(request with { Threshold = 2 }));
        Assert.False(reply.Valid(request with { PropertyName = "Height" }));
        Assert.False((reply with { Status = "StaleObservation" }).Valid(request));
        Assert.False((data with { Candidates = [4] }).Valid(1));
        Assert.False((data with { Associated = 2, Candidates = [1, 1] }).Valid(1));
        Assert.False((data with { Collected = int.MaxValue, Pending = int.MaxValue }).Valid(1));
        Assert.False((data with { Skipped = 1 }).Valid(1));
        Assert.False((data with { Pending = 1, Surviving = 1 }).Valid(1));
        Assert.False((data with { ElapsedMs = 60000 }).Valid(1));
    }

    [Fact]
    public void SdkRequiresTheAdvertisedCapabilityAndTheSameSelection()
    {
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "retention", Generation: 2,
            Retention: new("start", "Width", 100, null));
        Assert.False(request.ValidRequest(false, elementsAvailable: true));
        Assert.True(request.ValidRequest(false, elementsAvailable: true, retentionAvailable: true));
        Assert.False((request with { Generation = null }).ValidRequest(false, elementsAvailable: true, retentionAvailable: true));
        var reply = request with { Retention = null, Cohort = new("RetentionUnavailable") };
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Generation = 3 }).ValidResponse(request));
        Assert.False((reply with { Route = new("StaleElement") }).ValidResponse(request));
        Assert.False((reply with { History = new("StaleElement") }).ValidResponse(request));
        Assert.False((reply with { BindingRetention = true }).ValidResponse(request));
    }

    [Fact]
    public void WinUiRowSamplingCannotUseATimerOnlyProviderOrReply()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "rowRetention",
            Generation: 3, Retention: new("start", "Width", 1, null));
        Assert.False(request.ValidRequest(false, elementsAvailable: true, retentionAvailable: true));
        Assert.True(request.ValidRequest(false, elementsAvailable: true, retentionAvailable: true, bindingRows: true));
        Assert.False((request with { Generation = 0 }).ValidRequest(false, elementsAvailable: true,
            retentionAvailable: true, bindingRows: true));
        Assert.False((request with { PropertyName = "Width" }).ValidRequest(false, elementsAvailable: true,
            retentionAvailable: true, bindingRows: true));
        var connect = new WinUiMessage(1, 1, request.Registration, Guid.Empty, "connect");
        var announced = connect with { Session = request.Session, BindingRows = true, BindingRetention = true, NamedElements = true };
        Assert.True(announced.ValidResponse(connect));
        Assert.False((announced with { NamedElements = null }).ValidResponse(connect));
        Assert.False((announced with { BindingRetention = null }).ValidResponse(connect));
        Assert.False((announced with { BindingRows = false }).ValidResponse(connect));
        var reply = request with { Retention = null, Cohort = new("RetentionUnavailable") };
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Method = "retention" }).ValidResponse(request));
        Assert.False((reply with { Generation = 4 }).ValidResponse(request));
        Assert.False((reply with { PropertyName = "Height" }).ValidResponse(request));
        Assert.False((reply with { BindingRetention = true }).ValidResponse(request));
    }

    private static void RoundTrip<T>(object value)
    {
        var json = JsonSerializer.SerializeToElement(value, PipeFrame.Options);
        var decoded = json.Deserialize<T>(PipeFrame.Options);
        Assert.True(JsonElement.DeepEquals(json.GetProperty("retention"),
            JsonSerializer.SerializeToElement(decoded, PipeFrame.Options).GetProperty("retention")));
    }
}
