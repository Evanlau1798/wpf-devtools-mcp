using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Theory]
    [InlineData("bad-source")]
    [InlineData("bad-state")]
    [InlineData("bad-previous")]
    [InlineData("clear-local")]
    [InlineData("clear-unset")]
    [InlineData("unrelated")]
    [InlineData("extra")]
    public void LocalPropertyEditRejectsInconsistentReadbacks(string scenario)
    {
        var key = Guid.NewGuid().ToString("N");
        var before = new PropertySource("FrameworkElement", "Width", "Local", false, false, false, false, "Value",
            JsonSerializer.SerializeToElement(125), key, "Double");
        var operation = new PropertyChange("Width", key, before.Value!.Value, true, null);
        var after = before with { ChangeId = null, PropertyType = null, BaseSource = "Style" };
        var reply = new WpfDevTools.Inspector.PropertyChanged(operation, "Matched", after);
        Assert.True(reply.Valid(operation, before));
        var changed = scenario switch
        {
            "bad-source" => reply with { After = after with { BaseSource = "SyntheticSecret" } },
            "bad-state" => reply with { After = after with { ValueState = "SyntheticSecret" } },
            "bad-previous" => reply,
            "clear-local" => reply with { After = after with { BaseSource = "Local" } },
            "clear-unset" => reply with { After = after with { Value = null } },
            "unrelated" => reply with { After = after with { PropertyName = "Height" } },
            _ => reply with { After = after with { ChangeId = key } }
        };
        if (scenario == "bad-previous") before = before with { BaseSource = "Style" };
        Assert.False(changed.Valid(operation, before));
    }

    [Fact]
    public async Task LocalPropertyEditIsAnExplicitNonIdempotentAction()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        foreach (var name in new[] { "set_dp_value", "clear_dp_value" })
        {
            var tool = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == name);
            var flags = tool.GetProperty("annotations");
            Assert.False(flags.TryGetProperty("readOnlyHint", out var safe) && safe.GetBoolean());
            Assert.False(flags.TryGetProperty("idempotentHint", out var retry) && retry.GetBoolean());
            Assert.False(flags.TryGetProperty("destructiveHint", out var destructive) && !destructive.GetBoolean());
            var required = tool.GetProperty("inputSchema").GetProperty("required").EnumerateArray()
                .Select(x => x.GetString()).OrderBy(x => x, StringComparer.Ordinal);
            string[] common = ["changeId", "elementId", "expectedValue", "propertyName", "targetId"];
            Assert.Equal(name == "set_dp_value" ? common.Append("value") : common, required);
        }

        Assert.False(InspectionProtocol.IsPassiveRead("changeProperty"));
        Assert.True(InspectionProtocol.SupportsAttach("changeProperty"));
    }

    private static string LocalKey(JsonElement x)
    {
        Assert.True(x.TryGetProperty("changeId", out var key), "Missing changeId for a reversible local edit");
        return Assert.IsType<string>(key.GetString());
    }

    [WpfFact]
    public async Task LocalPropertyEditRoundTripsWidthWithoutChangingTheSharedStyle()
    {
        var style = new Style(typeof(StackPanel));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 135d));
        var panel = new StackPanel { Style = style, Width = 125 };
        var other = new StackPanel { Style = style };
        panel.Children.Add(other);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "FrameworkElement.Width";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            Task<JsonElement> Set(string changeId, double expectedValue, double value, bool ok = true) =>
                client.Tool("set_dp_value", new { targetId, elementId, propertyName, changeId, expectedValue, value }, ok);
            Task<JsonElement> Clear(string changeId, double expectedValue, bool ok = true) =>
                client.Tool("clear_dp_value", new { targetId, elementId, propertyName, changeId, expectedValue }, ok);

            var first = await Read();
            Assert.Equal("Double", first.GetProperty("propertyType").GetString());
            var key = LocalKey(first);
            var after = await Set(key, 125, 145.5);
            Assert.Equal("Local", after.GetProperty("baseSource").GetString());
            Assert.Equal(145.5, after.GetProperty("value").GetDouble());
            Assert.Equal(145.5, panel.ReadLocalValue(FrameworkElement.WidthProperty));
            Assert.Equal(135d, other.Width);
            Assert.Equal("StaleChange", (await Clear(key, 145.5, false)).GetProperty("code").GetString());
            var next = await Clear(LocalKey(await Read()), 145.5);
            Assert.Equal("Style", next.GetProperty("baseSource").GetString());
            Assert.Equal(135d, next.GetProperty("value").GetDouble());
            Assert.Same(DependencyProperty.UnsetValue, panel.ReadLocalValue(FrameworkElement.WidthProperty));
            var fromStyle = await Read();
            Assert.Equal("NoLocalValue", (await Clear(LocalKey(fromStyle), 135, false)).GetProperty("code").GetString());
            await Set(LocalKey(await Read()), 135, 125);
            Assert.Equal(125d, panel.Width);
            Assert.Same(style, panel.Style);
            Assert.Same(style, other.Style);
            Assert.Equal(135d, other.Width);
        });
    }

    [WpfTheory]
    [InlineData("Width", "NaN", 121.75, "Double")]
    [InlineData("MaxHeight", "PositiveInfinity", 216, "Double")]
    [InlineData("Grid.Row", 0, 3, "Int32")]
    [InlineData("ClipToBounds", false, true, "Boolean")]
    [InlineData("HorizontalAlignment", "Stretch", "Center", "HorizontalAlignment")]
    public async Task LocalPropertyEditRespectsTheOriginalTypeAndRestoresAbsence(
        string propertyName, object expectedValue, object value, string type)
    {
        var panel = new StackPanel();
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var before = await Read();
            Assert.Equal(type, before.GetProperty("propertyType").GetString());
            var after = await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(before), expectedValue, value
            });
            Assert.Equal("Local", after.GetProperty("baseSource").GetString());
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(value), after.GetProperty("value")));
            var cleared = await client.Tool("clear_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()), expectedValue = value
            });
            Assert.Equal("Default", cleared.GetProperty("baseSource").GetString());
            Assert.True(JsonElement.DeepEquals(before.GetProperty("value"), cleared.GetProperty("value")));
        });
    }

    [WpfTheory]
    [InlineData("older-query")]
    [InlineData("recycled")]
    [InlineData("value")]
    [InlineData("rebound")]
    [InlineData("same-effective-value")]
    [InlineData("wrong-expected")]
    public async Task LocalPropertyEditRequiresTheSameObservationAndInstance(string kind)
    {
        var style = new Style(typeof(StackPanel));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 125d));
        var panel = new StackPanel { Width = 125, Style = style };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var key = LocalKey(await Read());
            switch (kind)
            {
                case "older-query": await Read(); break;
                case "recycled": panel.DataContext = new object(); panel.ClearValue(FrameworkElement.DataContextProperty); break;
                case "value": panel.Width = 137; break;
                case "same-effective-value": panel.ClearValue(FrameworkElement.WidthProperty); break;
                case "rebound": panel.SetBinding(FrameworkElement.WidthProperty,
                    new Binding("Width") { Source = new Border { Width = 125 } }); break;
            }
            var local = panel.ReadLocalValue(FrameworkElement.WidthProperty);
            var reply = await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = key,
                expectedValue = kind == "wrong-expected" ? 122 : 125, value = 166
            }, false);
            Assert.Equal("StaleChange", reply.GetProperty("code").GetString());
            Assert.Equal(local, panel.ReadLocalValue(FrameworkElement.WidthProperty));
        });
    }

    [WpfTheory]
    [InlineData("binding")]
    [InlineData("resource")]
    [InlineData("animated")]
    [InlineData("current")]
    [InlineData("readonly")]
    [InlineData("opaque")]
    public async Task LocalPropertyEditDoesNotOfferToReplaceAnExpressionOrNonRestorableValue(string kind)
    {
        var panel = new StackPanel();
        var dp = FrameworkElement.WidthProperty;
        var source = new Border { Width = 125 };
        switch (kind)
        {
            case "binding": panel.SetBinding(dp, new Binding("Width") { Source = source }); break;
            case "resource": panel.Resources["size"] = 125d; panel.SetResourceReference(dp, "size"); break;
            case "animated": panel.Width = 125; panel.BeginAnimation(dp, new DoubleAnimation(125, 125, TimeSpan.FromMinutes(2))); break;
            case "current": panel.SetCurrentValue(dp, 125d); break;
        }
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            string propertyName = kind switch { "readonly" => "ActualWidth", "opaque" => "Tag", _ => "Width" };
            var read = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            Assert.False(read.TryGetProperty("changeId", out var id) && id.ValueKind != JsonValueKind.Null);
            if (kind == "binding") { source.Width = 171; Assert.Equal(171d, panel.Width); }
            if (kind == "resource") { panel.Resources["size"] = 171d; Assert.Equal(171d, panel.Width); }
        });
    }

    [WpfTheory]
    [InlineData("125", 140)]
    [InlineData(125, "140")]
    [InlineData(125, "NaNextra")]
    [InlineData(125, -1)]
    [InlineData(125, true)]
    public async Task LocalPropertyEditRefusesInvalidValuesAndConsumesTheMatchingKey(object expectedValue, object value)
    {
        var panel = new StackPanel { Width = 125 };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            var changeId = LocalKey(await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName }));
            var failed = await client.Tool("set_dp_value", new
                { targetId, elementId, propertyName, changeId, expectedValue, value }, false);
            Assert.Equal("InvalidPropertyValue", failed.GetProperty("code").GetString());
            var replay = await client.Tool("clear_dp_value", new
                { targetId, elementId, propertyName, changeId, expectedValue = 125 }, false);
            Assert.Equal("StaleChange", replay.GetProperty("code").GetString());
            Assert.Equal(125d, panel.Width);
        });
    }

    [WpfFact]
    public async Task LocalPropertyEditDoesNotRetryWhenAppCodeReplacesTheWrittenValue()
    {
        var panel = new StackPanel { Width = 125 };
        int writes = 0;
        var watch = DependencyPropertyDescriptor.FromProperty(FrameworkElement.WidthProperty, typeof(StackPanel))!;
        void Change(object? sender, EventArgs args)
        {
            if (++writes == 1) panel.Width = 153;
        }
        watch.AddValueChanged(panel, Change);
        try
        {
            await WithPropertyTarget(panel, async (client, targetId, elementId) =>
            {
                const string propertyName = "Width";
                var changeId = LocalKey(await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName }));
                var reply = await client.Tool("set_dp_value", new
                    { targetId, elementId, propertyName, changeId, expectedValue = 125, value = 140 }, false);
                Assert.Equal("ChangedDuringEdit", reply.GetProperty("code").GetString());
                Assert.Equal(153d, panel.Width);
                Assert.Equal(2, writes);
            });
        }
        finally { watch.RemoveValueChanged(panel, Change); }
    }
}
