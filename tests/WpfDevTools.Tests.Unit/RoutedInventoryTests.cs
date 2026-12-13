using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public async Task RoutedInventoryIsDiscoverableWithoutAnApplication()
    {
        await using var client = new Client();
        await client.Initialize();
        var listing = await client.Invoke("tools/list", new { });
        var tool = Assert.Single(listing.GetProperty("tools").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "get_event_handlers");
        var properties = tool.GetProperty("inputSchema").GetProperty("properties");
        Assert.True(properties.TryGetProperty("elementId", out _));
        Assert.True(properties.TryGetProperty("eventName", out _));
        Assert.True(properties.TryGetProperty("ownerType", out _));
        Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }

    public sealed class InventoryButton : Button
    {
        internal int Called;
        internal void Active(object sender, RoutedEventArgs args) => Called++;
        internal void Hidden(object sender, RoutedEventArgs args) => Called += 100;
        internal static void First(object sender, RoutedEventArgs args) => args.Handled = true;
    }

    [WpfFact]
    public async Task RoutedInventorySeparatesRegistrationFromExecutionAndRejectsARecycledRow()
    {
        var panel = new StackPanel();
        var node = new InventoryButton { Name = "Probe", Width = 100, Height = 30, DataContext = new object() };
        panel.Children.Add(node);
        var signal = EventManager.RegisterRoutedEvent("InventorySignal", RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(InventoryButton));
        EventManager.RegisterClassHandler(typeof(InventoryButton), signal, (RoutedEventHandler)InventoryButton.First);
        node.AddHandler(signal, (RoutedEventHandler)node.Hidden);
        node.AddHandler(signal, (RoutedEventHandler)node.Active, true);
        node.AddHandler(signal, (RoutedEventHandler)node.Active, true);
        var style = new Style(typeof(InventoryButton));
        style.Setters.Add(new EventSetter(signal, (RoutedEventHandler)node.Hidden));
        node.Style = style;
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var page = await client.Tool("get_visual_tree", new { targetId, filter = nameof(InventoryButton) });
            var elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            var request = new { targetId, elementId, eventName = signal.Name };
            var result = await client.Tool("get_event_handlers", request);
            Assert.True(result.GetProperty("complete").GetBoolean());
            var items = result.GetProperty("handlers").EnumerateArray().ToArray();
            Assert.Equal(new[] { "class", "instance", "instance", "instance", "style" },
                items.Select(x => x.GetProperty("source").GetString()));
            Assert.Equal(new[] { "First", "Hidden", "Active", "Active", "Hidden" },
                items.Select(x => x.GetProperty("method").GetString()));
            Assert.Equal(new[] { false, false, true, true, false },
                items.Select(x => x.GetProperty("handledEventsToo").GetBoolean()));
            Assert.Equal(0, node.Called);
            node.RaiseEvent(new RoutedEventArgs(signal, node));
            Assert.Equal(2, node.Called);
            node.RemoveHandler(signal, (RoutedEventHandler)node.Active);
            result = await client.Tool("get_event_handlers", request);
            Assert.Equal(4, result.GetProperty("handlers").GetArrayLength());
            Assert.Equal(2, node.Called);
            var missing = await client.Tool("get_event_handlers", request with { eventName = "NoSuchEvent" }, false);
            Assert.Equal("UnknownEvent", missing.GetProperty("code").GetString());
            node.DataContext = new object();
            var stale = await client.Tool("get_event_handlers", request, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("handlers", out _));
        });
    }
}
