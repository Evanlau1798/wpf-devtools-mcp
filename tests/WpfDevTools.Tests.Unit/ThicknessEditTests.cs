using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task ThicknessEditDoesNotOfferToReplaceNonRestorablePadding()
    {
        var button = new Button { Template = null, Height = 30, Padding = new Thickness(-1, 2, 3, 4) };
        await WithPropertyTarget(new StackPanel { Children = { button } }, async (client, targetId, panelId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = panelId, filter = "Button" });
            var elementId = tree.GetProperty("nodes").EnumerateArray().Single().GetProperty("elementId").GetString();
            var seen = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Padding" });
            Assert.Equal("Local", seen.GetProperty("baseSource").GetString());
            Assert.Equal(-1, seen.GetProperty("value")[0].GetInt32());
            Assert.False(seen.TryGetProperty("changeId", out var key) && key.ValueKind != JsonValueKind.Null,
                "Never offer an edit when the original local padding cannot be set back.");
            Assert.Equal(new Thickness(-1, 2, 3, 4), button.Padding);
        });
    }

    [WpfFact]
    public async Task ThicknessEditRestoresAStyleUnderTheOriginalLocalMargin()
    {
        var style = new Style(typeof(StackPanel));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8, 7, 6, 5)));
        var peer = new StackPanel { Style = style };
        var panel = new StackPanel { Style = style, Children = { peer }, Margin = new Thickness(1, 2, 3, 4) };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "FrameworkElement.Margin";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var reading = await Read();
            Assert.Equal("Thickness", reading.GetProperty("propertyType").GetString());
            var local = reading.GetProperty("value");
            Assert.Equal(new double[] { 1, 2, 3, 4 }, local.EnumerateArray().Select(x => x.GetDouble()));
            var updated = await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(reading), expectedValue = local,
                value = new[] { -1, 2.75, 5, 6 }
            });
            Assert.Equal(new Thickness(-1, 2.75, 5, 6), panel.Margin);
            var cleared = await client.Tool("clear_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()), expectedValue = updated.GetProperty("value")
            });
            Assert.Equal("Style", cleared.GetProperty("baseSource").GetString());
            Assert.Equal(new double[] { 8, 7, 6, 5 }, cleared.GetProperty("value").EnumerateArray().Select(x => x.GetDouble()));
            Assert.Same(DependencyProperty.UnsetValue, panel.ReadLocalValue(FrameworkElement.MarginProperty));
            var styled = await Read();
            Assert.Equal("apply", styled.GetProperty("styleAction").GetString());
            await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(styled), expectedValue = styled.GetProperty("value"),
                action = "apply", value = new[] { 1, 3, 5, 7 }
            });
            Assert.Equal(new Thickness(1, 3, 5, 7), panel.Margin);
            Assert.Same(style, panel.Style.BasedOn);
            Assert.Same(style, peer.Style);
            Assert.Equal(new Thickness(8, 7, 6, 5), peer.Margin);
            var variant = await Read();
            Assert.Equal("restore", variant.GetProperty("styleAction").GetString());
            await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(variant),
                expectedValue = variant.GetProperty("value"), action = "restore"
            });
            Assert.Same(style, panel.Style);
            Assert.Equal(peer.Margin, panel.Margin);
            await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()),
                expectedValue = cleared.GetProperty("value"), value = local
            });
            Assert.Equal(new Thickness(1, 2, 3, 4), panel.Margin);
        });
    }

    [WpfFact]
    public async Task ThicknessEditRequiresFourFiniteExactNumbersAndPreservesAnEqualRebinding()
    {
        var panel = new StackPanel { Margin = new Thickness(1, 2, 3, 4) };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Margin";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var before = await Read();
            foreach (object bad in new object[]
            {
                5, new[] { 1, 2 }, new[] { 0, 1, 2, 3, 4 }, new object[] { "NaN", 2, 3, 4 },
                new object[] { "5", 2, 3, 4 }, new object[] { true, 2, 3, 4 }, new[] { 1L, 2, 3, 9007199254740993L }
            })
            {
                var result = await client.Tool("set_dp_value", new
                {
                    targetId, elementId, propertyName, changeId = LocalKey(await Read()),
                    expectedValue = before.GetProperty("value"), value = bad
                }, false);
                Assert.Equal("InvalidPropertyValue", result.GetProperty("code").GetString());
                Assert.Equal(new Thickness(1, 2, 3, 4), panel.Margin);
            }

            var previous = await Read();
            var source = new Border { Margin = panel.Margin };
            var binding = panel.SetBinding(FrameworkElement.MarginProperty, new Binding("Margin") { Source = source });
            var reply = await client.Tool("clear_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(previous), expectedValue = before.GetProperty("value")
            }, false);
            Assert.Equal("StaleChange", reply.GetProperty("code").GetString());
            Assert.Same(binding, panel.ReadLocalValue(FrameworkElement.MarginProperty));
            Assert.True((await Read()).GetProperty("isExpression").GetBoolean());
            source.Margin = new Thickness(10, 9, 8, 7);
            Assert.Equal(source.Margin, panel.Margin);
        });
    }

    [WpfTheory]
    [InlineData("Border", "Padding")]
    [InlineData("Border", "BorderThickness")]
    [InlineData("Button", "Padding")]
    [InlineData("Button", "BorderThickness")]
    public async Task ThicknessEditRestoresTheSelectedBorderOrControl(string kind, string propertyName)
    {
        FrameworkElement field = kind == "Border" ? new Border() : new Button { Template = null };
        field.Height = 30;
        var dp = field is Border
            ? (propertyName == "Padding" ? Border.PaddingProperty : Border.BorderThicknessProperty)
            : (propertyName == "Padding" ? Control.PaddingProperty : Control.BorderThicknessProperty);
        field.SetValue(dp, new Thickness(1, 2, 3, 4));
        await WithPropertyTarget(new StackPanel { Children = { field } }, async (client, targetId, panelId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = panelId, filter = kind });
            var elementId = tree.GetProperty("nodes").EnumerateArray().Single().GetProperty("elementId").GetString();
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var original = await Read();
            var rejected = await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(original),
                expectedValue = original.GetProperty("value"), value = new[] { -1, 1, 2, 3 }
            }, false);
            Assert.Equal("InvalidPropertyValue", rejected.GetProperty("code").GetString());
            Assert.Equal(new Thickness(1, 2, 3, 4), field.ReadLocalValue(dp));
            var changed = await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()),
                expectedValue = original.GetProperty("value"), value = new[] { 1.125, 2, 3, 6 }
            });
            Assert.Equal(new Thickness(1.125, 2, 3, 6), field.ReadLocalValue(dp));
            await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()),
                expectedValue = changed.GetProperty("value"), value = original.GetProperty("value")
            });
            Assert.Equal(new Thickness(1, 2, 3, 4), field.ReadLocalValue(dp));
        });
    }
}
