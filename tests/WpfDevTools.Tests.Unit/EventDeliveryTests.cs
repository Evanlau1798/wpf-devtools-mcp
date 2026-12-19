using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task FollowForwardsBatchesBeforeReplyAndLeavesOriginalCursorReadable()
    {
        var panel = new StackPanel { Width = 125 };
        var peer = new Border { Width = 125 };
        panel.Children.Add(peer);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var listing = await client.Invoke("tools/list", new { });
            foreach (var t in listing.GetProperty("tools").EnumerateArray().Where(t =>
                t.GetProperty("name").GetString() is WatchTool or "trace_routed_events"))
            {
                Assert.False(t.GetProperty("inputSchema").GetProperty("properties").TryGetProperty("server", out _));
            }
            const string propertyName = "Width";
            var start = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
            var subscriptionId = start.GetProperty("subscriptionId").GetString();
            var args = new { targetId, elementId, propertyName, subscriptionId, action = "follow", afterSequence = 0 };
            var batches = new List<JsonElement>();
            client.Notification = (verb, data) =>
            {
                Assert.Equal("notifications/wpf-devtools/changes", verb);
                Assert.Equal(targetId, data.GetProperty("targetId").GetString());
                Assert.Equal(elementId, data.GetProperty("elementId").GetString());
                Assert.Equal(subscriptionId, data.GetProperty("subscriptionId").GetString());
                Assert.Equal(propertyName, data.GetProperty("propertyName").GetString());
                batches.Add(data);
                if (batches.Count != 1) return;
                peer.Width = 158;
                panel.Width = 145;
                panel.Width = 145;
                panel.Width = 125;
            };
            for (int i=1; i<=70; i++) panel.Width = 160 + i;
            await client.Tool(WatchTool, args with { propertyName = "Height" }, false);
            await client.Tool(WatchTool, args with { afterSequence = 71 }, false);
            await client.Tool(WatchTool, args with { subscriptionId = Guid.NewGuid().ToString("N") }, false);
            Assert.Empty(batches);
            var end = await client.Tool(WatchTool, args);
            Assert.Equal("followed", end.GetProperty("status").GetString());
            Assert.Equal(2, end.GetProperty("notificationCount").GetInt32());
            Assert.Equal(72, end.GetProperty("lastSequence").GetInt32());
            Assert.Equal(6, end.GetProperty("missed").GetInt32());
            Assert.Equal(2, batches.Count);
            Assert.Equal(6, batches[0].GetProperty("missed").GetInt32());
            Assert.Equal(0, batches[1].GetProperty("missed").GetInt32());
            var values = batches.SelectMany(batch => batch.GetProperty("changes").EnumerateArray()).ToArray();
            Assert.Equal(Enumerable.Range(7,66), values.Select(v => v.GetProperty("sequence").GetInt32()));
            Assert.Equal(Enumerable.Range(167,64).Concat([145,125]), values.Select(v => v.GetProperty("value").GetInt32()));
            var tail = await client.Tool(WatchTool, args with { action = "read", afterSequence = 70 });
            Assert.Equal(2, tail.GetProperty("changes").GetArrayLength());
            var quiet = await client.Tool(WatchTool, args with { afterSequence = 72 });
            Assert.Equal(0, quiet.GetProperty("notificationCount").GetInt32());
            await client.Tool(WatchTool, args with { action = "stop", afterSequence = 72 });
            panel.Width = 99;
            var stale = await client.Tool(WatchTool, args, false);
            Assert.Equal("StaleSubscription", stale.GetProperty("code").GetString());
            Assert.Equal(2, batches.Count);
        });
    }

    [WpfFact]
    public async Task FollowDoesNotContinuePastARecycledRow()
    {
        var panel = new StackPanel { Width = 125, DataContext = new object() };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var first = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
            var subscriptionId = first.GetProperty("subscriptionId").GetString();
            var args = new { targetId, elementId, propertyName, subscriptionId, action = "follow" };
            int delivered = 0;
            client.Notification = (_, batch) =>
            {
                Assert.Equal(145, Assert.Single(batch.GetProperty("changes").EnumerateArray()).GetProperty("value").GetDouble());
                delivered++;
                panel.DataContext = new object();
                panel.Width = 173;
            };
            panel.Width = 145;
            var rejected = await client.Tool(WatchTool, args, false);
            Assert.Contains(rejected.GetProperty("code").GetString(), new[] { "StaleElement", "StaleSubscription" });
            Assert.False(rejected.TryGetProperty("changes", out _));
            Assert.Equal(1, delivered);
        });
    }

    [WpfFact]
    public async Task FollowPublishesOnlySelectedHandledRouteAndRejectsExpiredTarget()
    {
        var panel = new StackPanel();
        var peer = new Border();
        panel.Children.Add(peer);
        var signal = EventManager.RegisterRoutedEvent("FollowMe", RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(StackPanel));
        int raised = 0;
        panel.AddHandler(signal, new RoutedEventHandler((_, e) => { raised++; e.Handled = true; }));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string tool = "trace_routed_events";
            var eventName = signal.Name;
            var start = await client.Tool(tool, new { targetId, elementId, eventName });
            var subscriptionId = start.GetProperty("subscriptionId").GetString();
            var args = new { targetId, elementId, eventName, subscriptionId, action = "follow" };
            var batches = new List<JsonElement>();
            client.Notification = (verb, body) =>
            {
                Assert.Equal("notifications/wpf-devtools/visits", verb);
                Assert.Equal(subscriptionId, body.GetProperty("subscriptionId").GetString());
                Assert.Equal(eventName, body.GetProperty("eventName").GetString());
                batches.Add(body);
            };
            peer.RaiseEvent(new RoutedEventArgs(signal, peer));
            panel.RaiseEvent(new RoutedEventArgs(signal, panel));
            var end = await client.Tool(tool, args);
            Assert.Equal("followed", end.GetProperty("status").GetString());
            var visits = Assert.Single(batches).GetProperty("visits").EnumerateArray().ToArray();
            Assert.True(visits.Length >= 3);
            Assert.Equal(visits.Length, end.GetProperty("lastSequence").GetInt32());
            Assert.Equal(0, visits[0].GetProperty("distance").GetInt32());
            Assert.Single(visits, item => item.GetProperty("distance").GetInt32() == 0);
            Assert.All(visits, item => Assert.True(item.GetProperty("handled").GetBoolean()));
            Assert.Equal(2, raised);
            await client.Tool(tool, args with { action = "stop" });
            await client.Tool(tool, args, false);
            await client.Tool(tool, args with { targetId = Guid.NewGuid().ToString("N") }, false);
            Assert.Single(batches);
        });
    }
}
