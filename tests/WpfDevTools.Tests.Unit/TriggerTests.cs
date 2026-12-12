using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task TriggerFactsReportContendersWithTheSameValueAndKeepOtherSettersIndependent()
    {
        static Style Build(bool reverse)
        {
            var basis = new Style(typeof(Button));
            var style = new Style(typeof(Button), basis);
            var enabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = true };
            var visible = new Trigger { Property = UIElement.VisibilityProperty, Value = Visibility.Visible };
            enabled.Setters.Add(new Setter(FrameworkElement.WidthProperty, 98d));
            enabled.Setters.Add(new Setter(FrameworkElement.HeightProperty, 31d));
            visible.Setters.Add(new Setter(FrameworkElement.WidthProperty, 98d));
            basis.Triggers.Add(reverse ? visible : enabled);
            style.Triggers.Add(reverse ? enabled : visible);
            return style;
        }
        var left = new Button { Name = "Left", Style = Build(false), OverridesDefaultStyle = true };
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var id = (await AppearanceIds(client, targetId))["Left"];
            foreach (bool reverse in new[] { false, true })
            {
                if (reverse) left.Style = Build(true);
                Assert.Equal(98, left.Width);
                Assert.Equal(31, left.Height);
                var result = await client.Tool("get_triggers", new { targetId, elementId = id });
                var facts = result.GetProperty("triggers").EnumerateArray().ToList();
                Assert.Equal(2, facts.Count);
                Assert.Equal(1, facts[0].GetProperty("depth").GetInt32());
                Assert.Equal(reverse ? "IsEnabled" : "Visibility",
                    facts[1].GetProperty("conditions")[0].GetProperty("propertyName").GetString());
                for (int i = 0; i < 2; i++)
                {
                    var width = facts[i].GetProperty("setters")[0];
                    Assert.Equal(1, width.GetProperty("winnerIndex").GetInt32());
                    Assert.Equal(i == 0 ? "Overridden" : "Effective", width.GetProperty("effect").GetString());
                }
                var height = facts[reverse ? 1 : 0].GetProperty("setters")[1];
                Assert.Equal("Effective", height.GetProperty("effect").GetString());
            }
        });
    }

    [WpfFact]
    public async Task TriggerFactsDoNotInvokeCustomComparisonOrClaimAnUnverifiedWinner()
    {
        var row = new TriggerRow(true);
        var left = new Button { Name = "Left", Tag = row, OverridesDefaultStyle = true };
        var style = new Style(typeof(Button));
        var first = new Trigger { Property = UIElement.IsEnabledProperty, Value = true };
        first.Setters.Add(new Setter(FrameworkElement.WidthProperty, 20d));
        var second = new Trigger { Property = FrameworkElement.TagProperty, Value = new TriggerRow(false) };
        second.Setters.Add(new Setter(FrameworkElement.WidthProperty, 31d));
        style.Triggers.Add(first);
        style.Triggers.Add(second);
        left.Style = style;
        left.Triggers.Add(new EventTrigger(FrameworkElement.LoadedEvent));
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            Assert.Equal(20, left.Width);
            Assert.True(row.Comparisons > 0);
            var before = row.Counts();
            var report = await client.Tool("get_triggers", new { targetId, elementId });
            Assert.Equal(before, row.Counts());
            Assert.DoesNotContain("Private", report.GetRawText());
            var facts = report.GetProperty("triggers");
            Assert.Equal("Unknown", facts[1].GetProperty("match").GetString());
            Assert.Equal("Unknown", facts[0].GetProperty("setters")[0].GetProperty("effect").GetString());
            Assert.Equal("Loaded", facts[2].GetProperty("eventName").GetString());
            Assert.Equal("Event", facts[2].GetProperty("match").GetString());
        });
    }

    [WpfFact]
    public async Task TriggerFactsIdentifyOwnedPartsAndWithholdProtectedTemplateNames()
    {
        var left = new Button { Name = "Left", OverridesDefaultStyle = true };
        static ControlTemplate Make(string tag) => (ControlTemplate)XamlReader.Parse($"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
              <Grid><{tag} x:Name="Slot{tag}"/></Grid>
              <ControlTemplate.Triggers>
                <Trigger SourceName="Slot{tag}" Property="IsEnabled" Value="True">
                  <Setter TargetName="Slot{tag}" Property="Width" Value="92"/>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        left.Template = Make("Border");
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            var report = await client.Tool("get_triggers", new { targetId, elementId });
            var fact = Assert.Single(report.GetProperty("triggers").EnumerateArray());
            Assert.Equal("Template", fact.GetProperty("layer").GetString());
            Assert.Equal("Matched", fact.GetProperty("match").GetString());
            var setter = fact.GetProperty("setters")[0];
            Assert.Equal("SlotBorder", setter.GetProperty("targetName").GetString());
            Assert.Equal("Effective", setter.GetProperty("effect").GetString());
            left.Template = Make("PasswordBox");
            panel.UpdateLayout();
            var blocked = await client.Tool("get_triggers", new { targetId, elementId }, false);
            Assert.DoesNotContain("SlotPasswordBox", blocked.GetRawText());
            Assert.Equal("TriggersUnavailable", blocked.GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public async Task TriggerFactsPreserveEmptyResultsAndRefuseUnboundedOrStaleTargets()
    {
        var left = new Button { Name = "Left", OverridesDefaultStyle = true };
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            var args = new { targetId, elementId };
            var empty = await client.Tool("get_triggers", args);
            Assert.Empty(empty.GetProperty("triggers").EnumerateArray());
            var style = new Style(typeof(Button));
            for (var i = 0; i < 129; i++)
            {
                var trigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = true };
                trigger.Setters.Add(new Setter(FrameworkElement.WidthProperty, 37d));
                style.Triggers.Add(trigger);
            }
            left.Style = style;
            var full = await client.Tool("get_triggers", args, false);
            Assert.Equal("TriggerLimit", full.GetProperty("code").GetString());
            Assert.False(full.TryGetProperty("triggers", out JsonElement _));
            left.DataContext = new TriggerRow(false);
            var stale = await client.Tool("get_triggers", args, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
        });
    }

    private sealed class TriggerRow(bool value)
    {
        internal int Reads, Comparisons, Formats;
        public bool Ready { get { Reads++; return value; } }
        public override bool Equals(object? obj) { Comparisons++; return ReferenceEquals(this, obj); }
        public override int GetHashCode() => 8;
        public override string ToString() { Formats++; return "PrivateRow"; }
        internal (int, int, int) Counts() => (Reads, Comparisons, Formats);
    }

    [WpfFact]
    public async Task TriggerFactsNeedAHigherSourceToProveAnUnresolvedSetterIsOverridden()
    {
        var row = new TriggerRow(true);
        var left = new Button { Name = "Left", DataContext = row, Tag = row, OverridesDefaultStyle = true };
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 20d));
        var multi = new MultiDataTrigger();
        multi.Conditions.Add(new Condition(new Binding("Tag") { RelativeSource = RelativeSource.Self },
            new TriggerRow(false)));
        multi.Conditions.Add(new Condition(new Binding("Ready"), true));
        multi.Setters.Add(new Setter(FrameworkElement.WidthProperty, 41d));
        multi.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 12d));
        style.Triggers.Add(multi);
        left.Style = style;
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            foreach (var local in new[] { false, true })
            {
                if (local) left.Width = 20;
                Assert.Equal(20, left.Width);
                var before = row.Counts();
                var report = await client.Tool("get_triggers", new { targetId, elementId });
                Assert.Equal(before, row.Counts());
                var fact = Assert.Single(report.GetProperty("triggers").EnumerateArray());
                Assert.Equal("Unknown", fact.GetProperty("match").GetString());
                Assert.Equal("ExpressionNotCreated", fact.GetProperty("conditions")[1].GetProperty("evidence").GetString());
                var setters = fact.GetProperty("setters");
                Assert.Equal(local ? "Local" : "Style", setters[0].GetProperty("baseSource").GetString());
                Assert.Equal("Default", setters[1].GetProperty("baseSource").GetString());
                Assert.Equal(local ? "Overridden" : "Unknown", setters[0].GetProperty("effect").GetString());
                Assert.Equal("Unknown", setters[1].GetProperty("effect").GetString());
            }
        });
    }

    [WpfFact]
    public async Task TriggerFactsAttributeDefaultStyleTriggersToTheActiveTheme()
    {
        var left = new TriggerThemeButton { Name = "Left" };
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            foreach (bool enabled in new[] { true, false })
            {
                left.IsEnabled = enabled;
                Assert.Equal(enabled ? 76d : 65d, left.Width);
                Assert.Equal(BaseValueSource.DefaultStyleTrigger,
                    DependencyPropertyHelper.GetValueSource(left, FrameworkElement.WidthProperty).BaseValueSource);
                var report = await client.Tool("get_triggers", new { targetId, elementId });
                var facts = report.GetProperty("triggers").EnumerateArray().ToArray();
                Assert.Equal(2, facts.Length);
                Assert.Equal(new[] { 0, 1 }, facts.Select(f => f.GetProperty("order").GetInt32()));
                Assert.All(facts, f =>
                {
                    Assert.Equal("Theme", f.GetProperty("layer").GetString());
                    Assert.Equal("DefaultStyleTrigger", f.GetProperty("setters")[0].GetProperty("baseSource").GetString());
                });
                Assert.Equal(enabled ? "Overridden" : "Effective", facts[0].GetProperty("setters")[0].GetProperty("effect").GetString());
                Assert.Equal(enabled ? "Effective" : "Inactive", facts[1].GetProperty("setters")[0].GetProperty("effect").GetString());
            }
        });
    }

    private static Style MultiConditionStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 20d));
        var data = new DataTrigger { Binding = new Binding("Ready"), Value = "True" };
        data.Setters.Add(new Setter(FrameworkElement.WidthProperty, 41d));
        var both = new MultiTrigger();
        both.Conditions.Add(new Condition(UIElement.IsEnabledProperty, true));
        both.Conditions.Add(new Condition(UIElement.VisibilityProperty, Visibility.Visible));
        both.Setters.Add(new Setter(FrameworkElement.WidthProperty, 52d));
        var multi = new MultiDataTrigger();
        multi.Conditions.Add(new Condition(new Binding("Ready"), true));
        multi.Conditions.Add(new Condition(new Binding("IsEnabled") { RelativeSource = RelativeSource.Self }, true));
        multi.Setters.Add(new Setter(FrameworkElement.WidthProperty, 63d));
        style.Triggers.Add(data);
        style.Triggers.Add(both);
        style.Triggers.Add(multi);
        return style;
    }

    [WpfFact]
    public async Task TriggerFactsKeepUncreatedConditionsUnknownAndReportPerSetterResults()
    {
        var first = new TriggerRow(true);
        var second = new TriggerRow(false);
        var style = MultiConditionStyle();
        var left = new Button { Name = "Left", Style = style, OverridesDefaultStyle = true };
        var right = new Button { Name = "Right", Style = style, IsEnabled = false, OverridesDefaultStyle = true };
        var panel = new StackPanel { DataContext = first, Children = { left, right } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            async Task<JsonElement[]> Inspect(string name)
            {
                var ids = await AppearanceIds(client, targetId);
                var before = (first.Counts(), second.Counts());
                var result = await client.Tool("get_triggers", new { targetId, elementId = ids[name] });
                Assert.Equal(before, (first.Counts(), second.Counts()));
                Assert.DoesNotContain("Private", result.GetRawText());
                var entries = result.GetProperty("triggers").EnumerateArray().ToArray();
                Assert.Equal(new[] { "DataTrigger", "MultiTrigger", "MultiDataTrigger" },
                    entries.Select(e => e.GetProperty("kind").GetString()));
                Assert.Equal(new[] { 1, 2, 2 }, entries.Select(e => e.GetProperty("conditions").GetArrayLength()));
                Assert.Equal("Ready", entries[0].GetProperty("conditions")[0].GetProperty("path").GetString());
                Assert.Equal("IsEnabled", entries[1].GetProperty("conditions")[0].GetProperty("propertyName").GetString());
                return entries;
            }

            static string? Effect(JsonElement e) => e.GetProperty("setters")[0].GetProperty("effect").GetString();
            static string? Match(JsonElement e) => e.GetProperty("match").GetString();
            Assert.Equal(63, left.Width);
            Assert.Equal(41, right.Width);
            var rows = await Inspect("Left");
            Assert.Equal("Unknown", Match(rows[0]));
            Assert.Equal("ExpressionNotCreated", rows[0].GetProperty("conditions")[0].GetProperty("evidence").GetString());
            Assert.Equal("Matched", Match(rows[1]));
            Assert.Equal("Overridden", Effect(rows[1]));
            Assert.Equal("Effective", Effect(rows[2]));
            var other = await Inspect("Right");
            Assert.Equal("Matched", Match(other[0]));
            Assert.Equal("Effective", Effect(other[0]));
            Assert.Equal("Unmatched", Match(other[2]));
            left.Width = 63;
            var covered = await Inspect("Left");
            Assert.Equal("Matched", Match(covered[2]));
            Assert.Equal("Overridden", Effect(covered[2]));
            Assert.Equal("Local", covered[2].GetProperty("setters")[0].GetProperty("baseSource").GetString());
            left.ClearValue(FrameworkElement.WidthProperty);
            panel.DataContext = second;
            panel.UpdateLayout();
            Assert.Equal(52, left.Width);
            Assert.Equal(20, right.Width);
            Assert.Equal("Effective", Effect((await Inspect("Left"))[1]));
            Assert.All(await Inspect("Right"), e => Assert.Equal("Unmatched", Match(e)));
            left.IsEnabled = false;
            right.IsEnabled = true;
            Assert.Equal(20, left.Width);
            Assert.Equal(52, right.Width);
            Assert.Equal("Effective", Effect((await Inspect("Right"))[1]));
        });
    }
}
