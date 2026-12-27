using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData(WatchTool)]
    [InlineData("trace_routed_events")]
    [InlineData(LeakTool)]
    public async Task ObservationRejectsAnAncestorDataRoundTrip(string tool)
    {
        var panel = new StackPanel { DataContext = new object() };
        panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Amount") { Source = new StatusItem(120) });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            bool route = tool == "trace_routed_events";
            var args = new Dictionary<string, object> { ["targetId"] = targetId, ["elementId"] = elementId };
            if (route)
            {
                args["eventName"] = "RequestBringIntoView";
                args["ownerType"] = typeof(FrameworkElement).FullName!;
            }
            else args["propertyName"] = "Width";
            string key = tool == LeakTool ? "observationId" : "subscriptionId";
            var started = await client.Tool(tool, args);
            args[key] = started.GetProperty(key).GetString()!;
            args["action"] = "read";

            var window = Window.GetWindow(panel);
            var before = window.DataContext;
            var local = panel.DataContext;
            window.DataContext = new object();
            window.DataContext = before;
            Assert.Same(local, panel.DataContext);
            Assert.True(panel.IsVisible);

            var stale = await client.Tool(tool, args, false);
            Assert.Equal(tool == LeakTool ? "StaleObservation" : "StaleSubscription", stale.GetProperty("code").GetString());
        });
    }
}
