using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    public sealed class InventoryTemplateChild : Border { }

    [WpfFact]
    public async Task RoutedInventoryReadsRealizedTemplateRegistrationsWithoutCallingThem()
    {
        var panel = new StackPanel();
        var control = new ContentControl();
        var signal = EventManager.RegisterRoutedEvent("InTemplate", RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(InventoryButton));
        int observed = 0;
        RoutedEventHandler sampled = (_, _) => observed++;
        var root = new FrameworkElementFactory(typeof(InventoryTemplateChild), "Child");
        root.AddHandler(signal, sampled, true);
        root.AddHandler(signal, sampled, true);
        root.AddHandler(signal, sampled, false);
        control.Template = new ControlTemplate(typeof(ContentControl)) { VisualTree = root };
        panel.Children.Add(control);
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = nameof(InventoryTemplateChild) });
            var elementId = tree.GetProperty("nodes").EnumerateArray().Single().GetProperty("elementId").GetString();
            Assert.IsType<InventoryTemplateChild>(control.Template.FindName("Child", control));
            var request = new { targetId, elementId, eventName = signal.Name };
            var report = await client.Tool("get_event_handlers", request);
            Assert.True(report.GetProperty("complete").GetBoolean());
            var calls = report.GetProperty("handlers").EnumerateArray().ToArray();
            Assert.Equal(3, calls.Length);
            Assert.All(calls, c => Assert.Equal("parentTemplate", c.GetProperty("source").GetString()));
            Assert.Equal(new[] { true, true, false }, calls.Select(c => c.GetProperty("handledEventsToo").GetBoolean()));
            Assert.Equal(0, observed);
            var dispatchId = report.GetProperty("dispatchId").GetString();
            var result = await client.Tool("fire_routed_event", new { targetId, elementId, eventName = signal.Name, dispatchId });
            Assert.False(result.GetProperty("handled").GetBoolean());
            Assert.Equal(3, observed);
        });
    }

    [WpfFact]
    public async Task RoutedInventoryRequiresAnExactOwnerAndBoundsDelegateExpansion()
    {
        var panel = new StackPanel();
        const string eventName = "AmbiguousSignal";
        var signal = EventManager.RegisterRoutedEvent(eventName, RoutingStrategy.Direct, typeof(RoutedEventHandler), typeof(StackPanel));
        EventManager.RegisterRoutedEvent(eventName, RoutingStrategy.Tunnel, typeof(RoutedEventHandler), typeof(InventoryButton));
        int observed = 0;
        RoutedEventHandler first = (_, _) => observed++;
        RoutedEventHandler second = (_, _) => observed += 2;
        panel.AddHandler(signal, first + second);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var failure = await client.Tool("get_event_handlers", new { targetId, elementId, eventName }, false);
            Assert.Equal("AmbiguousEvent", failure.GetProperty("code").GetString());
            var query = new { targetId, elementId, eventName, ownerType = typeof(StackPanel).FullName };
            var report = await client.Tool("get_event_handlers", query);
            Assert.Equal("Direct", report.GetProperty("strategy").GetString());
            var calls = report.GetProperty("handlers").EnumerateArray().ToArray();
            Assert.Equal(2, calls.Length);
            Assert.Equal(new[] { 1, 2 }, calls.Select(c => c.GetProperty("invocation").GetInt32()));
            Assert.All(calls, c => Assert.Equal(1, c.GetProperty("registration").GetInt32()));
            for (int i = 0; i < 48; i++) panel.AddHandler(signal, first);
            failure = await client.Tool("get_event_handlers", query, false);
            Assert.Equal("HandlerLimit", failure.GetProperty("code").GetString());
            Assert.False(failure.TryGetProperty("handlers", out _));
            var dispatchId = report.GetProperty("dispatchId").GetString();
            await client.Tool("fire_routed_event", new { targetId, elementId, eventName, query.ownerType, dispatchId }, false);
            Assert.Equal(0, observed);
        });
    }

    [WpfTheory]
    [InlineData("KeyDown")]
    [InlineData("Loaded")]
    [InlineData("Unloaded")]
    public async Task RoutedInventoryOmitsDispatchForLifecycleOrSpecialArguments(string eventName)
    {
        await WithPropertyTarget(new StackPanel(), async (client, targetId, elementId) =>
        {
            var report = await client.Tool("get_event_handlers", new { targetId, elementId, eventName });
            Assert.True(!report.TryGetProperty("dispatchId", out var key) ||
                key.ValueKind == System.Text.Json.JsonValueKind.Null);
        });
    }

    [Fact]
    public void RoutedInventoryRejectsMixedOrUnorderedEvidence()
    {
        var query = new RoutedQuery("Click", null, null);
        var item = new RoutedRegistration("instance", null, "Form", "Save", true, 1, 1);
        var reply = new RoutedReport("Observed", "Click", "ButtonBase", "Bubble", [item], []);
        Assert.True(reply.Valid(query));
        Assert.False((reply with { Handled = true }).Valid(query));
        Assert.False((reply with { Unavailable = ["instance"] }).Valid(query));
        Assert.False((reply with { Handlers = [item, item] }).Valid(query));
        Assert.False((reply with { EventName = "LostFocus" }).Valid(query));
        Assert.False((reply with { Handlers = [item with { Source = "other" }] }).Valid(query));
        Assert.False((reply with { Handlers = [item with { Method = "bad\nmethod" }] }).Valid(query));
        Assert.False((reply with { DispatchId = Guid.NewGuid().ToString("N"), Unavailable = ["class"] }).Valid(query));
        Assert.False((reply with { Status = "StaleElement" }).Valid(query));
    }
}
