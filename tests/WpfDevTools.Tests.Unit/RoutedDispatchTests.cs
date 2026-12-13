using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void RoutedInventoryAndDispatchUseDifferentAttachPermissions()
    {
        Assert.True(InspectionProtocol.IsPassiveRead("eventHandlers"));
        Assert.False(InspectionProtocol.IsPassiveRead("raiseEvent"));
        Assert.True(InspectionProtocol.SupportsAttach("eventHandlers"));
        Assert.True(InspectionProtocol.SupportsAttach("raiseEvent"));
    }

    [WpfTheory]
    [InlineData("normal")]
    [InlineData("throw")]
    [InlineData("recycle")]
    public async Task RoutedDispatchHasOneIdentityAndNeverRunsTwice(string mode)
    {
        var panel = new StackPanel { DataContext = new object() };
        var signal = EventManager.RegisterRoutedEvent("DispatchTest" + mode, RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(StackPanel));
        var calls = 0;
        bool same = false;
        panel.AddHandler(signal, new RoutedEventHandler((sender, args) =>
        {
            calls++;
            same = ReferenceEquals(sender, panel) && ReferenceEquals(args.OriginalSource, panel) &&
                ReferenceEquals(args.Source, panel);
            args.Handled = true;
            if (mode == "throw") throw new InvalidOperationException("never publish this string");
        }));
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var query = new { targetId, elementId, eventName = signal.Name };
            var view = await client.Tool("get_event_handlers", query);
            Assert.Equal(0, calls);
            var args = new { targetId, elementId, eventName = signal.Name,
                dispatchId = view.GetProperty("dispatchId").GetString() };
            if (mode == "recycle")
            {
                var owner = panel.DataContext;
                panel.DataContext = new object();
                panel.DataContext = owner;
            }
            var reply = await client.Tool("fire_routed_event", args, mode == "normal");
            if (mode == "normal")
            {
                Assert.True(reply.GetProperty("handled").GetBoolean());
                Assert.Equal("Raised", reply.GetProperty("status").GetString());
            }
            else
            {
                Assert.Equal(mode == "throw" ? "DispatchInterrupted" : "StaleDispatch",
                    reply.GetProperty("code").GetString());
                Assert.DoesNotContain("never publish", reply.GetRawText());
            }
            await client.Tool("fire_routed_event", args, false);
            Assert.Equal(mode == "recycle" ? 0 : 1, calls);
            Assert.Equal(mode != "recycle", same);
        });
    }
}
