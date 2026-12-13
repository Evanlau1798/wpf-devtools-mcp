using System.Text.Json;
using System.Text.Json.Nodes;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class RenderStatsWireTests
{
    [Fact]
    public void RenderStatsReportTheRetainedTailAndCountOnlyIntervalsBetweenRetainedCallbacks()
    {
        var log = new FrameLog();
        for (int i = 1; i <= 520; i++) log.Add(i);
        var report = log.Finish(true);
        Assert.Equal(520, report.Callbacks);
        Assert.Equal(8, report.Dropped);
        Assert.Equal(511, report.IntervalMs!.Count);
        Assert.Equal(new FrameDistribution(512, 264.5, 495, 520), report.FrameDurationMs);
        Assert.True((report with { SampleMs = 1000, VisualCount = 1 }).Valid(true));
        Assert.False((report with { SampleMs = 1000, VisualCount = 1 }).Valid(false));

        var empty = new FrameLog().Finish(false);
        Assert.Null(empty.FrameDurationMs);
        Assert.Null(empty.IntervalMs);
        var one = new FrameLog();
        one.Add();
        var only = one.Finish(false);
        Assert.Equal(1, only.Callbacks);
        Assert.Null(only.IntervalMs);
        Assert.Null(only.FrameDurationMs);
    }

    [Fact]
    public void RenderStatsRejectCrossedFieldsAndImpossibleIntervals()
    {
        var request = new WinUiMessage(1, 3, Guid.NewGuid(), Guid.NewGuid(), "renderStats");
        Assert.False(request.ValidRequest(false, elementsAvailable: true));
        Assert.False(request.ValidResponse(request));
        var reply = JsonSerializer.SerializeToNode(request, PipeFrame.Options)!;
        var samples = JsonNode.Parse("""
            {
              "sampleMs": 1002, "callbacks": 0, "dropped": 0, "intervalMs": null,
              "frameDurationMs": null, "visualCount": 9
            }
            """)!;
        reply["frames"] = samples;
        bool Valid() => reply.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(request);
        Assert.True(Valid());
        samples["callbacks"] = 2;
        Assert.False(Valid());
        samples["intervalMs"] = JsonNode.Parse("""{"count":1,"median":17,"p95":17,"maximum":17}""");
        Assert.False(Valid());
        samples["frameDurationMs"] = JsonNode.Parse("""{"count":2,"median":3,"p95":5,"maximum":5}""");
        Assert.True(Valid());
        samples["dropped"] = 1;
        Assert.False(Valid());
        samples["dropped"] = 0;
        samples["intervalMs"]!["maximum"] = 1004;
        Assert.False(Valid());
        samples["intervalMs"]!["maximum"] = 17;
        samples["frameDurationMs"]!["p95"] = 2;
        Assert.False(Valid());
        samples["frameDurationMs"]!["p95"] = 5;
        reply["generation"] = 5;
        Assert.False(Valid());
        reply["generation"] = null;
        Assert.True(Valid());
        reply["method"] = "ping";
        var ping = request with { Method = "ping" };
        Assert.False(reply.Deserialize<WinUiMessage>(PipeFrame.Options)!.ValidResponse(ping));
    }
}
