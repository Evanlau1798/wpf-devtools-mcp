using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void BindingPartStatusValidatesTheLeafAndRejectsCrossedWatches()
    {
        string id = Guid.NewGuid().ToString("N");
        var start = new WpfDevTools.Inspector.WatchRequest("Width", "start", null, 0);
        var encoded = JsonSerializer.SerializeToNode(start, WpfDevTools.Inspector.PipeFrame.Options)!;
        encoded["bindingPartId"] = id;
        var leaf = encoded.Deserialize<WpfDevTools.Inspector.WatchRequest>(WpfDevTools.Inspector.PipeFrame.Options)!;
        Assert.True(WpfDevTools.Inspector.BindingHistory.Available(leaf));
        Assert.False(leaf.Valid());
        encoded["bindingPartId"] = "";
        Assert.False(WpfDevTools.Inspector.BindingHistory.Available(
            encoded.Deserialize<WpfDevTools.Inspector.WatchRequest>(WpfDevTools.Inspector.PipeFrame.Options)!));
        var page = new WpfDevTools.Inspector.BindingHistory("started", Guid.NewGuid().ToString("N"), "Width",
            "Active", false, "Active", false, Changes: []);
        Assert.True(page.Valid(start));
        Assert.False(page.Valid(leaf));
        var json = JsonSerializer.SerializeToNode(page, WpfDevTools.Inspector.PipeFrame.Options)!;
        json["bindingPartId"] = id;
        bool Valid() => json.Deserialize<WpfDevTools.Inspector.BindingHistory>(
            WpfDevTools.Inspector.PipeFrame.Options)!.Valid(leaf);
        Assert.False(Valid());
        json["partIndex"] = 0;
        Assert.False(Valid());
        json["partIndex"] = 64;
        Assert.False(Valid());
        json["partIndex"] = 1;
        Assert.True(Valid());
        json["bindingPartId"] = Guid.NewGuid().ToString("N");
        Assert.False(Valid());
    }

    [WpfFact]
    public async Task BindingPartStatusRejectsRecycledParentsBeforeStart()
    {
        var panel = new StackPanel { DataContext = new object() };
        var source = new StatusItem(100);
        panel.SetBinding(FrameworkElement.WidthProperty, new PriorityBinding
        {
            Bindings = { new Binding("Amount") { Source = source } }
        });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var focus = new { targetId, elementId, propertyName = "Width" };
            var snapshot = await client.Tool("get_bindings", focus);
            var bindingPartId = snapshot.GetProperty("bindings")[0].GetProperty("parts")[1]
                .GetProperty("bindingPartId").GetString();
            var window = Window.GetWindow(panel);
            var previous = window.DataContext;
            window.DataContext = new object();
            window.DataContext = previous;
            var attempt = await client.Tool(StatusTool, new { targetId, elementId, focus.propertyName, bindingPartId }, false);
            Assert.Equal("WatchUnavailable", attempt.GetProperty("code").GetString());
        });
    }

    private sealed class FirstWidth : IMultiValueConverter
    {
        internal int Calls;
        public object Convert(object[] values, Type type, object parameter, CultureInfo culture)
        {
            Calls++;
            return values[0];
        }
        public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    [WpfTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BindingPartStatusStaysWithTheSelectedExpression(bool priority)
    {
        var panel = new StackPanel();
        var source = new StatusRoot();
        var converter = new FirstWidth();
        void Bind()
        {
            var a = new Binding("Branch.Amount") { Source = source, Mode = BindingMode.OneWay };
            var b = new Binding("Amount") { Source = new StatusItem(100), Mode = BindingMode.OneWay };
            BindingBase group = priority
                ? new PriorityBinding { Bindings = { a, b } }
                : new MultiBinding { Bindings = { a, b }, Converter = converter, FallbackValue = 100d };
            panel.SetBinding(FrameworkElement.WidthProperty, group);
        }
        Bind();
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var focus = new { targetId, elementId, propertyName };
            int reads = source.Reads, calls = converter.Calls;
            var unscoped = await client.Tool("get_bindings", new { targetId, elementId });
            Assert.DoesNotContain("bindingPartId", unscoped.GetRawText());

            async Task<JsonElement> Scan()
            {
                var scan = await client.Tool("get_bindings", focus);
                var parts = scan.GetProperty("bindings")[0].GetProperty("parts");
                Assert.Equal(3, parts.GetArrayLength());
                Assert.False(parts[0].TryGetProperty("bindingPartId", out _));
                return parts;
            }
            var parts = await Scan();
            var bindingPartId = parts[1].GetProperty("bindingPartId").GetString();
            var second = parts[2].GetProperty("bindingPartId").GetString();
            Assert.NotEqual(second, bindingPartId);
            var query = new { targetId, elementId, propertyName, bindingPartId };
            Assert.Equal("WatchUnavailable", (await client.Tool(StatusTool, focus, false)).GetProperty("code").GetString());
            var first = await client.Tool(StatusTool, query);
            Assert.Equal(1, first.GetProperty("partIndex").GetInt32());
            Assert.Equal("Active", first.GetProperty("initial").GetString());
            var id = first.GetProperty("subscriptionId").GetString();
            Assert.Equal(reads, source.Reads);
            Assert.Equal(calls, converter.Calls);

            source.Set(new object());
            Assert.Equal(100, panel.Width);
            var read = new { targetId, elementId, propertyName, bindingPartId, subscriptionId = id, action = "read" };
            var result = await client.Tool(StatusTool, read);
            Assert.Equal("PathError", result.GetProperty("current").GetString());
            Assert.False(result.GetProperty("currentUsingFallback").GetBoolean());
            Assert.Equal("PathError", Assert.Single(result.GetProperty("changes").EnumerateArray())
                .GetProperty("bindingStatus").GetString());
            Assert.Equal("StaleSubscription", (await client.Tool(StatusTool,
                read with { bindingPartId = second }, false)).GetProperty("code").GetString());
            source.Set(new StatusItem(100));
            var stopped = await client.Tool(StatusTool, read with { action = "stop" });
            Assert.Equal("Active", stopped.GetProperty("current").GetString());
            Assert.Equal(2, stopped.GetProperty("lastSequence").GetInt64());
            Assert.Equal(reads + 2, source.Reads);

            Bind();
            Assert.Equal("WatchUnavailable", (await client.Tool(StatusTool, query, false)).GetProperty("code").GetString());
            var fresh = (await Scan())[2].GetProperty("bindingPartId").GetString();
            var next = await client.Tool(StatusTool, query with { bindingPartId = fresh });
            Assert.Equal(2, next.GetProperty("partIndex").GetInt32());
            var other = read with { bindingPartId = fresh, subscriptionId = next.GetProperty("subscriptionId").GetString() };
            if (priority)
            {
                Assert.Equal("Inactive", next.GetProperty("initial").GetString());
                source.Set(null);
                source.Set(new StatusItem(100));
                var status = await client.Tool(StatusTool, other);
                Assert.Equal("Inactive", status.GetProperty("current").GetString());
                Assert.Equal("Active", Assert.Single(status.GetProperty("changes").EnumerateArray())
                    .GetProperty("bindingStatus").GetString());
            }
            Bind();
            Assert.Equal("StaleSubscription", (await client.Tool(StatusTool, other, false)).GetProperty("code").GetString());
        });
    }
}
