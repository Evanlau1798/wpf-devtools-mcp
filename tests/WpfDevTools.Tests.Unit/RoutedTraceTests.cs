using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task RoutedTraceRejectsAnUnreportablePathWithoutLeavingAnyObservers()
    {
        var source = new InventoryButton { Height = 24 };
        FrameworkElement child = source;
        for (int i = 0; i < 130; i++) child = new Border { Child = child };
        var panel = new StackPanel { Children = { child } };
        var signal = EventManager.RegisterRoutedEvent("TooDeepRoute", RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(InventoryButton));
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = nameof(InventoryButton) });
            var elementId = tree.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            var args = new { targetId, elementId, eventName = signal.Name };
            var denied = await client.Tool("trace_routed_events", args, false);
            Assert.Equal("TraceUnavailable", denied.GetProperty("code").GetString());
            var inventory = await client.Tool("get_event_handlers", args);
            Assert.Empty(inventory.GetProperty("handlers").EnumerateArray());
            var direct = EventManager.RegisterRoutedEvent("DeepLocalRoute", RoutingStrategy.Direct,
                typeof(RoutedEventHandler), typeof(InventoryButton));
            await client.Tool("trace_routed_events", args with { eventName = direct.Name });
        });
    }

    [WpfTheory]
    [InlineData(RoutingStrategy.Tunnel)]
    [InlineData(RoutingStrategy.Bubble)]
    [InlineData(RoutingStrategy.Direct)]
    public async Task RoutedTraceReportsActualVisitsAndIgnoresSiblingEvents(RoutingStrategy strategy)
    {
        var panel = new StackPanel();
        var inner = new StackPanel();
        var selected = new InventoryButton { Name = "Selected", Height = 30 };
        var peer = new InventoryButton { Name = "Peer", Height = 30 };
        panel.Children.Add(inner);
        inner.Children.Add(selected);
        inner.Children.Add(peer);
        string eventName = "RouteProbe" + strategy;
        var signal = EventManager.RegisterRoutedEvent(eventName, strategy, typeof(RoutedEventHandler), typeof(InventoryButton));
        int called = 0;
        selected.AddHandler(signal, new RoutedEventHandler((_, e) => { called++; e.Handled = true; }));
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = nameof(InventoryButton) });
            var elementId = tree.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            var args = new { targetId, elementId, eventName };
            var opened = await client.Tool("trace_routed_events", args);
            Assert.Equal(strategy.ToString(), opened.GetProperty("strategy").GetString());
            var subscriptionId = opened.GetProperty("subscriptionId").GetString();
            Assert.True(Guid.TryParseExact(subscriptionId, "N", out _));
            Assert.Equal(0, called);
            peer.RaiseEvent(new RoutedEventArgs(signal, peer));
            selected.RaiseEvent(new RoutedEventArgs(signal, selected));
            var read = new { targetId, elementId, eventName, action = "read", subscriptionId };
            var trace = await client.Tool("trace_routed_events", read);
            Assert.Equal(1, called);
            var visits = trace.GetProperty("visits").EnumerateArray().ToArray();
            var distances = visits.Select(v => v.GetProperty("distance").GetInt32()).ToArray();
            Assert.Equal(Enumerable.Range(1, visits.Length), visits.Select(v => v.GetProperty("sequence").GetInt32()));
            Assert.Equal(0, trace.GetProperty("missed").GetInt32());
            Assert.Single(visits, v => v.GetProperty("distance").GetInt32() == 0);
            if (strategy == RoutingStrategy.Direct) Assert.Single(visits);
            else
            {
                Assert.True(distances.Length >= 3);
                var sorted = distances.Order().ToArray();
                Assert.Equal(strategy == RoutingStrategy.Bubble ? sorted : sorted.Reverse(), distances);
            }
            foreach (var visit in visits)
            {
                bool handled = strategy != RoutingStrategy.Tunnel || visit.GetProperty("distance").GetInt32() == 0;
                Assert.Equal(handled, visit.GetProperty("handled").GetBoolean());
            }
            var status = await client.Tool("trace_routed_events", new
            {
                targetId, elementId, eventName, action = "stop", subscriptionId, afterSequence = visits.Length
            });
            Assert.Empty(status.GetProperty("visits").EnumerateArray());
            selected.RaiseEvent(new RoutedEventArgs(signal, selected));
            Assert.Equal(2, called);
            await client.Tool("trace_routed_events", read, false);
            var inventory = await client.Tool("get_event_handlers", args);
            Assert.Single(inventory.GetProperty("handlers").EnumerateArray());
        });
    }
}
