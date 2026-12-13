using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("KeyDown")]
    [InlineData("PreviewKeyDown")]
    public async Task RoutedTraceAcceptsTheActualKeyboardEventType(string eventName)
    {
        var panel = new StackPanel();
        var signal = eventName == "KeyDown" ? Keyboard.KeyDownEvent : Keyboard.PreviewKeyDownEvent;
        Assert.Equal(typeof(KeyEventHandler), signal.HandlerType);
        int independent = 0;
        panel.AddHandler(signal, new KeyEventHandler((_, e) => { independent++; e.Handled = true; }));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            string ownerType = signal.OwnerType.FullName!;
            var query = new { targetId, elementId, eventName, ownerType };
            var started = await client.Tool("trace_routed_events", query);
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(panel), 1, Key.F9)
                { RoutedEvent = signal, Source = panel };
            panel.RaiseEvent(args);
            Assert.True(args.Handled);
            Assert.Equal(1, independent);
            var ended = await client.Tool("trace_routed_events", new
            {
                targetId, elementId, eventName, ownerType, action = "stop",
                subscriptionId = started.GetProperty("subscriptionId").GetString()
            });
            var selected = Assert.Single(ended.GetProperty("visits").EnumerateArray(),
                visit => visit.GetProperty("distance").GetInt32() == 0);
            Assert.True(selected.GetProperty("handled").GetBoolean());
            Assert.False(selected.TryGetProperty("key", out _));
        });
    }

    [WpfTheory]
    [InlineData("context")]
    [InlineData("unloaded")]
    [InlineData("tree")]
    [InlineData("summary")]
    public async Task RoutedDispatchDetachesImmediatelyWhenItsSelectionEnds(string reason)
    {
        var panel = new StackPanel();
        var signal = EventManager.RegisterRoutedEvent("Detach" + reason, RoutingStrategy.Direct,
            typeof(RoutedEventHandler), typeof(StackPanel));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            int Listeners()
            {
                var store = typeof(UIElement).GetProperty("EventHandlersStore", flags)!.GetValue(panel);
                if (store == null) return 0;
                var method = store.GetType().GetMethod("GetRoutedEventHandlers", flags | BindingFlags.Public)!;
                return (method.Invoke(store, [FrameworkElement.UnloadedEvent]) as Array)?.Length ?? 0;
            }
            int before = Listeners();
            var report = await client.Tool("get_event_handlers", new { targetId, elementId, eventName = signal.Name });
            var dispatchId = report.GetProperty("dispatchId").GetString();
            Assert.Equal(before + 1, Listeners());
            switch (reason)
            {
                case "context": panel.DataContext = new object(); break;
                case "unloaded": panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); break;
                case "tree": await client.Tool("get_visual_tree", new { targetId }); break;
                case "summary": await client.Tool("get_ui_summary", new { targetId }); break;
            }
            Assert.Equal(before, Listeners());
            var denied = await client.Tool("fire_routed_event",
                new { targetId, elementId, eventName = signal.Name, dispatchId }, false);
            Assert.Equal("StaleDispatch", denied.GetProperty("code").GetString());
        });
    }
}
