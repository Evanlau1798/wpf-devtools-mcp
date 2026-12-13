using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("binding")]
    [InlineData("resource")]
    public async Task StyleSetterOverrideRestoresOnlyTheStyleWhenAnExpressionTakesOver(string mode)
    {
        var original = LayoutStyle();
        var panel = new StackPanel { Style = original };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()),
                expectedValue = 135, action = "apply", value = 165
            });
            var source = new Border { Width = 152 };
            if (mode == "binding")
                panel.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding("Width") { Source = source });
            else
            {
                panel.Resources["preferred"] = 152d;
                panel.SetResourceReference(FrameworkElement.WidthProperty, "preferred");
            }
            var local = panel.ReadLocalValue(FrameworkElement.WidthProperty);
            Assert.Equal(152d, panel.Width);
            var view = await Read();
            Assert.True(view.GetProperty("isExpression").GetBoolean());
            Assert.Equal("restore", view.GetProperty("styleAction").GetString());
            await client.Tool("clear_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(view), expectedValue = 152
            }, false);
            await client.Tool("set_dp_value", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()), expectedValue = 152, value = 179
            }, false);
            Assert.Same(local, panel.ReadLocalValue(FrameworkElement.WidthProperty));
            var result = await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(await Read()), expectedValue = 152,
                action = "restore"
            });
            Assert.True(result.GetProperty("isExpression").GetBoolean());
            Assert.Same(local, panel.ReadLocalValue(FrameworkElement.WidthProperty));
            Assert.Same(original, panel.Style);
            source.Width = 178;
            panel.Resources["preferred"] = 178d;
            Assert.Equal(178d, panel.Width);
            panel.ClearValue(FrameworkElement.WidthProperty);
            Assert.Equal(135d, panel.Width);
        });
    }

    private static Style LayoutStyle()
    {
        var style = new Style(typeof(StackPanel)) { Setters = { new Setter(FrameworkElement.WidthProperty, 135d) } };
        style.Triggers.Add(new Trigger
        {
            Property = UIElement.IsEnabledProperty, Value = false,
            Setters = { new Setter(FrameworkElement.WidthProperty, 170d) }
        });
        return style;
    }

    [WpfTheory]
    [InlineData("normal")]
    [InlineData("local")]
    [InlineData("trigger")]
    public async Task StyleSetterOverrideAffectsOnlyThisInstanceAndRestoresTheOriginal(string mode)
    {
        var original = LayoutStyle();
        var panel = new StackPanel { Style = original };
        var other = new StackPanel { Style = original };
        panel.Children.Add(other);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            var source = await Read();
            Assert.Equal("apply", source.GetProperty("styleAction").GetString());
            var args = new
            {
                targetId, elementId, propertyName, changeId = LocalKey(source),
                expectedValue = 135, action = "apply", value = 165
            };
            var applied = await client.Tool("override_style_setter", args);
            Assert.Equal("Style", applied.GetProperty("baseSource").GetString());
            Assert.Equal(165, applied.GetProperty("value").GetDouble());
            Assert.Same(DependencyProperty.UnsetValue, panel.ReadLocalValue(FrameworkElement.WidthProperty));
            Assert.Same(original, panel.Style.BasedOn);
            Assert.Equal(165d, panel.Width);
            Assert.Same(original, other.Style);
            Assert.Equal(135d, other.Width);
            var replay = await client.Tool("override_style_setter", args, false);
            Assert.Equal("StaleChange", replay.GetProperty("code").GetString());
            panel.IsEnabled = false;
            Assert.Equal(170d, panel.Width);
            panel.IsEnabled = true;
            Assert.Equal(165d, panel.Width);
            if (mode == "local") panel.Width = 152;
            if (mode == "trigger") panel.IsEnabled = false;
            var next = await Read();
            Assert.Equal("restore", next.GetProperty("styleAction").GetString());
            var restored = await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(next),
                expectedValue = next.GetProperty("value"), action = "restore"
            });
            Assert.Equal(mode switch { "local" => "Local", "trigger" => "StyleTrigger", _ => "Style" },
                restored.GetProperty("baseSource").GetString());
            Assert.Same(original, panel.Style);
            Assert.Equal(mode switch { "local" => 152d, "trigger" => 170d, _ => 135d }, panel.Width);
            panel.ClearValue(FrameworkElement.WidthProperty);
            panel.IsEnabled = true;
            Assert.Equal(135d, panel.Width);
            Assert.Equal(135d, other.Width);
            Assert.Same(original, other.Style);
        });
    }

    [WpfTheory]
    [InlineData("apply")]
    [InlineData("restore")]
    public async Task StyleSetterOverrideRejectsStyleReplacementEvenWithEqualValues(string action)
    {
        var panel = new StackPanel { Style = LayoutStyle() };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string propertyName = "Width";
            Task<JsonElement> Read() => client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            if (action == "restore")
            {
                var before = await Read();
                Assert.Equal("apply", before.GetProperty("styleAction").GetString());
                await client.Tool("override_style_setter", new
                {
                    targetId, elementId, propertyName, changeId = LocalKey(before),
                    expectedValue = 135, action = "apply", value = 135
                });
            }
            var selected = await Read();
            Assert.Equal(action, selected.GetProperty("styleAction").GetString());
            var replacement = LayoutStyle();
            panel.Style = replacement;
            var failed = await client.Tool("override_style_setter", new
            {
                targetId, elementId, propertyName, changeId = LocalKey(selected), action, expectedValue = 135,
                value = action == "apply" ? 181 : (int?)null
            }, false);
            Assert.Equal("StaleChange", failed.GetProperty("code").GetString());
            Assert.Same(replacement, panel.Style);
            Assert.Equal(135d, panel.Width);
        });
    }

    [WpfTheory]
    [InlineData("resource")]
    [InlineData("implicit")]
    [InlineData("duplicate")]
    [InlineData("local")]
    [InlineData("trigger")]
    public async Task StyleSetterOverrideSkipsUnverifiedStyleOrMaskedSetter(string kind)
    {
        var panel = new StackPanel();
        var style = LayoutStyle();
        if (kind == "duplicate") style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 135d));
        if (kind == "implicit") panel.Resources[typeof(StackPanel)] = style;
        else if (kind == "resource")
        {
            panel.Resources["choice"] = style;
            panel.SetResourceReference(FrameworkElement.StyleProperty, "choice");
        }
        else panel.Style = style;
        if (kind == "local") panel.Width = 150;
        if (kind == "trigger") panel.IsEnabled = false;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var x = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Width" });
            Assert.False(x.TryGetProperty("styleAction", out var a) && a.ValueKind != JsonValueKind.Null);
            if (kind == "resource")
            {
                var other = LayoutStyle();
                panel.Resources["choice"] = other;
                Assert.Same(other, panel.Style);
            }
        });
    }
}
