using System.Windows.Controls;
using System.Windows.Media;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void RenderStatsAreAnExplicitTimeLimitedOperationOnAttachedTargets()
    {
        Assert.False(InspectionProtocol.IsPassiveRead("renderStats"));
        Assert.True(InspectionProtocol.SupportsAttach("renderStats"));
    }

    [Fact]
    public async Task RenderStatsHaveNoGlobalOrElementScope()
    {
        await using var client = new Client();
        await client.Initialize();
        var listing = await client.Invoke("tools/list", new { });
        var tool = Assert.Single(listing.GetProperty("tools").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "get_render_stats");
        var arguments = tool.GetProperty("inputSchema").GetProperty("properties").EnumerateObject().ToArray();
        Assert.Equal("targetId", Assert.Single(arguments).Name);
        var denied = await client.Tool("get_render_stats", new { targetId = "expired" }, false);
        Assert.Equal("StaleTarget", denied.GetProperty("code").GetString());
    }

    [WpfFact]
    public async Task RenderStatsSeparateDispatcherCallbacksFromPresentationAndCountTheWindow()
    {
        var panel = new StackPanel { Children = { new Border() } };
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var before = await client.Tool("get_visual_count", new { targetId });
            var denied = await client.Tool("get_render_stats", new { targetId, elementId = panelId }, false);
            Assert.Equal("UnknownArgument", denied.GetProperty("code").GetString());
            int ticks = 0;
            void Frame(object? sender, EventArgs args) => ticks++;
            CompositionTarget.Rendering += Frame;
            try
            {
                var sample = await client.Tool("get_render_stats", new { targetId });
                Assert.Equal(targetId, sample.GetProperty("targetId").GetString());
                Assert.Equal("wpf", sample.GetProperty("framework").GetString());
                Assert.Equal("uiThread", sample.GetProperty("scope").GetString());
                Assert.Equal("Rendering", sample.GetProperty("eventName").GetString());
                Assert.Equal("unknown", sample.GetProperty("presentation").GetString());
                Assert.Equal(before.GetProperty("total").GetInt32(), sample.GetProperty("visualCount").GetInt32());
                int count = sample.GetProperty("callbacks").GetInt32();
                Assert.InRange(count, 2, ticks);
                double duration = sample.GetProperty("sampleMs").GetDouble();
                Assert.InRange(duration, 990, 5000);
                Assert.Equal(1000d * count / duration, sample.GetProperty("callbackHz").GetDouble(), 6);
                Assert.Equal(count - 1, sample.GetProperty("intervalMs").GetProperty("count").GetInt32()
                    + sample.GetProperty("dropped").GetInt32());
                Assert.False(sample.TryGetProperty("fps", out _));
                Assert.False(sample.TryGetProperty("frameDurationMs", out var field) && field.ValueKind ==
                    System.Text.Json.JsonValueKind.Object);
            }
            finally { CompositionTarget.Rendering -= Frame; }
        });
    }
}
