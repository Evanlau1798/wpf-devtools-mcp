using System.Text.Json;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private const string WatchTool = "watch_dp_changes";

    [WpfFact]
    public async Task PropertyWatchReturnsEffectiveBooleanValuesWithoutPeerOrDuplicateChanges()
    {
        var panel = new StackPanel();
        var peer = new Border();
        panel.Children.Add(peer);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            foreach (var propertyName in new[] { "IsEnabled", "IsHitTestVisible" })
            {
                var property = propertyName == "IsEnabled" ? Panel.IsEnabledProperty : Panel.IsHitTestVisibleProperty;
                var started = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
                Assert.True(started.GetProperty("initial").GetBoolean());
                var subscriptionId = started.GetProperty("subscriptionId").GetString();
                peer.SetValue(property, false);
                panel.SetValue(property, false);
                panel.SetValue(property, false);
                panel.SetValue(property, true);
                var read = new { targetId, elementId, propertyName, action = "read", subscriptionId };
                var history = await client.Tool(WatchTool, read);
                Assert.Equal(new[] { false, true }, history.GetProperty("changes").EnumerateArray()
                    .Select(change => change.GetProperty("value").GetBoolean()));
                var end = await client.Tool(WatchTool, read with { action = "stop" });
                Assert.Equal(2, end.GetProperty("lastSequence").GetInt64());
                panel.SetValue(property, false);
                var stale = await client.Tool(WatchTool, read, false);
                Assert.Equal("StaleSubscription", stale.GetProperty("code").GetString());
                panel.ClearValue(property);
            }
        });
    }

    [WpfFact]
    public async Task PropertyWatchRecordsTheBurstAndReturnsOnlyTheRequestedInterval()
    {
        var panel = new StackPanel { Width = 125 };
        var peer = new Border { Width = 125 };
        panel.Children.Add(peer);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var args = new { targetId, elementId, propertyName };
            var started = await client.Tool(WatchTool, args);
            var subscriptionId = started.GetProperty("subscriptionId").GetString();
            Assert.True(Guid.TryParseExact(subscriptionId, "N", out _));
            Assert.Equal("started", started.GetProperty("status").GetString());
            Assert.Equal(125, started.GetProperty("initial").GetDouble());
            var duplicate = await client.Tool(WatchTool, args, false);
            Assert.Equal("WatchActive", duplicate.GetProperty("code").GetString());
            peer.Width = 152;
            panel.Width = 145;
            panel.Width = 145;
            panel.Width = 125;
            var read = new { targetId, elementId, propertyName, action = "read", subscriptionId };
            var history = await client.Tool(WatchTool, read);
            var changes = history.GetProperty("changes").EnumerateArray().ToArray();
            Assert.Equal(new[] { 145d, 125d }, changes.Select(c => c.GetProperty("value").GetDouble()));
            Assert.Equal(new[] { 1, 2 }, changes.Select(c => c.GetProperty("sequence").GetInt32()));
            Assert.True(changes[1].GetProperty("elapsedMs").GetInt64() >= changes[0].GetProperty("elapsedMs").GetInt64());
            Assert.Equal(0, history.GetProperty("missed").GetInt32());
            await client.Tool(WatchTool, read with { subscriptionId = Guid.NewGuid().ToString("N") }, false);
            await client.Tool(WatchTool, read with { propertyName = "Height" }, false);
            await client.Tool(WatchTool, new { targetId, elementId, propertyName, action = "read", subscriptionId, afterSequence = 3 }, false);
            var tail = await client.Tool(WatchTool, new
            {
                targetId, elementId, propertyName, action = "stop", subscriptionId, afterSequence = 1
            });
            Assert.Equal("stopped", tail.GetProperty("status").GetString());
            Assert.Equal(125, Assert.Single(tail.GetProperty("changes").EnumerateArray()).GetProperty("value").GetDouble());
            panel.Width = 165;
            await client.Tool(WatchTool, read, false);
            var next = await client.Tool(WatchTool, args);
            Assert.NotEqual(subscriptionId, next.GetProperty("subscriptionId").GetString());
            Assert.Equal(165, next.GetProperty("initial").GetDouble());
            Assert.Empty(next.GetProperty("changes").EnumerateArray());
        });
    }

    [WpfFact]
    public async Task PropertyWatchReportsLossWithoutDuplicatingTheTail()
    {
        var panel = new StackPanel { Width = 125 };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var started = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
            var subscriptionId = started.GetProperty("subscriptionId").GetString();
            for (int i = 1; i <= 70; i++) panel.Width = 150 + i;
            var args = new { targetId, elementId, propertyName, subscriptionId, action = "read", afterSequence = 2 };
            var history = await client.Tool(WatchTool, args);
            Assert.Equal(4, history.GetProperty("missed").GetInt32());
            Assert.Equal(70, history.GetProperty("lastSequence").GetInt32());
            var events = history.GetProperty("changes").EnumerateArray().ToArray();
            Assert.Equal(64, events.Length);
            Assert.Equal(7, events[0].GetProperty("sequence").GetInt32());
            Assert.Equal(220, events[^1].GetProperty("value").GetDouble());
            var empty = await client.Tool(WatchTool, args with { afterSequence = 70 });
            Assert.Empty(empty.GetProperty("changes").EnumerateArray());
            Assert.Equal(0, empty.GetProperty("missed").GetInt32());
        });
    }

    [WpfTheory]
    [InlineData("recycled")]
    [InlineData("hidden")]
    [InlineData("summary")]
    public async Task PropertyWatchNeverReturnsARecycledElementsHistory(string change)
    {
        var row = new object();
        var panel = new StackPanel { Width = 125, DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var started = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
            var subscriptionId = started.GetProperty("subscriptionId").GetString();
            if (change == "summary") await client.Tool("get_ui_summary", new { targetId });
            if (change == "hidden") panel.Visibility = System.Windows.Visibility.Collapsed;
            if (change == "recycled") panel.DataContext = new object();
            panel.Width = 171;
            panel.DataContext = row;
            panel.Visibility = System.Windows.Visibility.Visible;
            var failure = await client.Tool(WatchTool,
                new { targetId, elementId, propertyName, subscriptionId, action = "read" }, false);
            Assert.False(failure.TryGetProperty("changes", out _));
        });
    }

    [WpfFact]
    public async Task PropertyWatchRejectsInvalidRequestsAndPreservesAuto()
    {
        await WithPropertyTarget(new StackPanel(), async (client, targetId, elementId) =>
        {
            var args = new { targetId, elementId, propertyName = "Width", action = "start", afterSequence = 0 };
            await client.Tool(WatchTool, args with { propertyName = "DataContext" }, false);
            await client.Tool(WatchTool, args with { action = "read" }, false);
            await client.Tool(WatchTool, args with { afterSequence = -1 }, false);
            var started = await client.Tool(WatchTool, args);
            Assert.Equal("NaN", started.GetProperty("initial").GetString());
        });
    }
}
