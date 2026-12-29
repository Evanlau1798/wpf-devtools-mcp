using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private static string ElementNamed(JsonElement tree, string name) =>
        tree.GetProperty("nodes").EnumerateArray().Single(node =>
            node.TryGetProperty("name", out var label) && label.GetString() == name).GetProperty("elementId").GetString()!;

    [WpfFact]
    public async Task VisibilityWatchReportsTheSelectedDpThroughSelfHiding()
    {
        var field = new Border { Name = "VisibilityField" };
        var peer = new Border();
        var parent = new StackPanel { Children = { field, peer } };
        var actual = new List<Visibility>();
        var dp = DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(Border));
        EventHandler changed = (_, _) => actual.Add(field.Visibility);
        dp.AddValueChanged(field, changed);
        try
        {
            await WithPropertyTarget(parent, async (client, targetId, _) =>
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
                string elementId = ElementNamed(tree, field.Name);
                const string propertyName = "Visibility";
                var started = await client.Tool(WatchTool, new { targetId, elementId, propertyName });
                Assert.Equal("Visible", started.GetProperty("initial").GetString());
                var read = new { targetId, elementId, propertyName, action = "read",
                    subscriptionId = started.GetProperty("subscriptionId").GetString() };
                peer.Visibility = Visibility.Hidden;
                field.Visibility = Visibility.Collapsed;
                field.Visibility = Visibility.Collapsed;
                field.Visibility = Visibility.Visible;
                field.Visibility = Visibility.Hidden;
                var current = await client.Tool(WatchTool, read);
                Assert.Equal(new[] { "Collapsed", "Visible", "Hidden" }, current.GetProperty("changes").EnumerateArray()
                    .Select(change => change.GetProperty("value").GetString()));
                Assert.Equal(new[] { Visibility.Collapsed, Visibility.Visible, Visibility.Hidden }, actual);
                field.Visibility = Visibility.Visible;
                var stopped = await client.Tool(WatchTool, read with { action = "stop" });
                Assert.Equal(4, stopped.GetProperty("lastSequence").GetInt64());
                await client.Tool(WatchTool, read, false);
            });
        }
        finally
        {
            dp.RemoveValueChanged(field, changed);
        }
    }
    [WpfTheory]
    [InlineData("ancestor")]
    [InlineData("opacity")]
    [InlineData("data")]
    [InlineData("reattach")]
    [InlineData("replace")]
    [InlineData("summary")]
    public async Task VisibilityWatchRevokesAnAlreadyHiddenSelection(string change)
    {
        var field = new Border { Name = "VisibilityField", DataContext = new object() };
        var data = new object();
        var parent = new StackPanel { DataContext = data, Children = { field } };
        await WithPropertyTarget(parent, async (client, targetId, _) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
            string elementId = ElementNamed(tree, field.Name);
            const string propertyName = "Visibility";
            var args = new { targetId, elementId, propertyName };
            var started = await client.Tool(WatchTool, args);
            var read = new { targetId, elementId, propertyName, action = "read",
                subscriptionId = started.GetProperty("subscriptionId").GetString() };
            field.Visibility = Visibility.Collapsed;
            var hidden = await client.Tool(WatchTool, read);
            Assert.Equal(1, hidden.GetProperty("lastSequence").GetInt64());
            switch (change)
            {
                case "ancestor":
                    parent.Visibility = Visibility.Collapsed;
                    parent.Visibility = Visibility.Visible;
                    break;
                case "opacity":
                    parent.Opacity = 0;
                    parent.Opacity = 1;
                    break;
                case "data":
                    parent.DataContext = new object();
                    parent.DataContext = data;
                    break;
                case "reattach":
                    parent.Children.Remove(field);
                    parent.Children.Insert(0, field);
                    break;
                case "replace":
                    parent.Children.Remove(field);
                    parent.Children.Add(new Border { Name = field.Name });
                    break;
                case "summary":
                    await client.Tool("get_ui_summary", new { targetId });
                    break;
            }
            field.Visibility = Visibility.Visible;
            var stale = await client.Tool(WatchTool, read, false);
            Assert.Equal("StaleSubscription", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("changes", out JsonElement _));
        });
    }
}
