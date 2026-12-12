using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task TemplateTreeAndAppliedStylesWithholdOversizedAndInapplicableResults()
    {
        var large = new Style(typeof(Button));
        for (int n = 0; n < 64; n++) large = new Style(typeof(Button), large);
        var button = new Button { Name = "Left", Style = large };
        var many = string.Concat(Enumerable.Repeat("<Border/>", 256));
        button.Template = (ControlTemplate)XamlReader.Parse($"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
              <Grid>{many}</Grid>
            </ControlTemplate>
            """);
        var panel = new StackPanel { Children = { button } };
        await WithPropertyTarget(panel, async (client, targetId, panelId) =>
        {
            var unsupported = await client.Tool("get_template_tree", new { targetId, elementId = panelId }, false);
            Assert.Equal("TemplateUnavailable", unsupported.GetProperty("code").GetString());
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Button" });
            var id = tree.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            var args = new { targetId, elementId = id };
            var styles = await client.Tool("get_applied_styles", args, false);
            Assert.Equal("StyleLimit", styles.GetProperty("code").GetString());
            Assert.False(styles.TryGetProperty("styles", out _));
            var template = await client.Tool("get_template_tree", args, false);
            Assert.Equal("TemplateLimit", template.GetProperty("code").GetString());
            Assert.False(template.TryGetProperty("nodes", out _));
        });
    }

    [WpfFact]
    public async Task TemplateTreeAndAppliedStylesDoNotReenterApplicationVisualAccessors()
    {
        var window = CreateWindow();
        try
        {
            var wrapper = new VisualCounter { Child = new Button { Name = "Action", Template = ButtonParts() } };
            window.Content = wrapper;
            window.UpdateLayout();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var inspection = new WpfDevTools.Inspector.WindowInspection(window);
            var id = Assert.Single(inspection.VisualTree(null, new(Filter: "Button"), default).Page!.Nodes).ElementId;
            Assert.NotNull(id);
            var counts = (wrapper.Counts, wrapper.ChildrenRead);
            Assert.Equal("StyleUnavailable", inspection.Diagnose("styles", id, new(null), default).Error);
            Assert.Equal("TemplateUnavailable", inspection.Diagnose("template", id, new(null), default).Error);
            Assert.Equal(counts, (wrapper.Counts, wrapper.ChildrenRead));
        }
        finally { window.Close(); }
    }

    private static ControlTemplate ButtonParts() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="PART_Shell">
            <StackPanel><TextBlock x:Name="Label"/><ContentPresenter x:Name="Slot"/></StackPanel>
          </Border>
        </ControlTemplate>
        """);

    private static async Task<Dictionary<string, string>> AppearanceIds(Client client, string targetId)
    {
        var tree = await client.Tool("get_visual_tree", new { targetId, pageSize = 64 });
        return tree.GetProperty("nodes").EnumerateArray()
            .Where(row => row.TryGetProperty("name", out var name) && name.GetString() is "Left" or "Right" or "Off")
            .ToDictionary(row => row.GetProperty("name").GetString()!, row => row.GetProperty("elementId").GetString()!);
    }

    [WpfFact]
    public async Task AppliedStylesDistinguishImplicitExplicitBasedOnAndThemeWithIdenticalResults()
    {
        var basis = new Style(typeof(Control));
        basis.Setters.Add(new Setter(FrameworkElement.WidthProperty, 97d));
        var style = new Style(typeof(Button), basis);
        style.Setters.Add(new Setter(Control.TemplateProperty, ButtonParts()));
        style.Setters.Add(new Setter(FrameworkElement.TagProperty, "PrivateTag"));
        var left = new Button { Name = "Left" };
        var right = new Button { Name = "Right", Style = style };
        var off = new Button { Name = "Off", Style = null };
        var panel = new StackPanel { Children = { left, right, off } };
        panel.Resources.Add(typeof(Button), style);
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var ids = await AppearanceIds(client, targetId);
            Task<JsonElement> Read(string key) =>
                client.Tool("get_applied_styles", new { targetId, elementId = ids[key] });
            Assert.Same(left.Style, right.Style);
            Assert.Equal(97d, left.Width);
            Assert.Equal(left.Width, right.Width);
            foreach (var name in new[] { "Left", "Right" })
            {
                var info = await Read(name);
                Assert.Equal(name == "Left" ? "ImplicitStyleReference" : "Local",
                    info.GetProperty("baseSource").GetString());
                Assert.DoesNotContain("Private", info.GetRawText());
                var styles = info.GetProperty("styles").EnumerateArray().ToList();
                Assert.Equal("Style", styles[0].GetProperty("layer").GetString());
                Assert.Equal("Button", styles[0].GetProperty("targetType").GetString());
                Assert.Equal(2, styles[0].GetProperty("setterCount").GetInt32());
                Assert.Equal("Control", styles[1].GetProperty("targetType").GetString());
                Assert.Equal(1, styles[1].GetProperty("depth").GetInt32());
                Assert.Equal("Theme", styles[2].GetProperty("layer").GetString());
                Assert.Equal(0, styles[2].GetProperty("depth").GetInt32());
            }
            var onlyTheme = await Read("Off");
            Assert.Equal("Local", onlyTheme.GetProperty("baseSource").GetString());
            Assert.All(onlyTheme.GetProperty("styles").EnumerateArray(),
                s => Assert.Equal("Theme", s.GetProperty("layer").GetString()));
            left.OverridesDefaultStyle = true;
            Assert.Equal(2, (await Read("Left")).GetProperty("styles").GetArrayLength());
            left.Style = null;
            Assert.Empty((await Read("Left")).GetProperty("styles").EnumerateArray());
            right.DataContext = new object();
            var stale = await client.Tool("get_applied_styles", new { targetId, elementId = ids["Right"] }, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public async Task TemplateTreeReportsOnlyOwnedPartsAndDoesNotRealizeCollapsedControls()
    {
        var template = ButtonParts();
        var left = new Button { Name = "Left", Template = template, Content = new TextBlock { Name = "PrivateContent" } };
        var right = new Button { Name = "Right", Template = template, Visibility = Visibility.Collapsed };
        var off = new Button { Name = "Off", Template = null };
        var panel = new StackPanel { Children = { left, right, off } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var ids = await AppearanceIds(client, targetId);
            Task<JsonElement> Read(string key) =>
                client.Tool("get_template_tree", new { targetId, elementId = ids[key] });
            Assert.Equal(0, VisualTreeHelper.GetChildrenCount(right));
            var inactive = await Read("Right");
            Assert.Equal("NotRealized", inactive.GetProperty("state").GetString());
            Assert.Empty(inactive.GetProperty("nodes").EnumerateArray());
            Assert.Equal(0, VisualTreeHelper.GetChildrenCount(right));
            Assert.Equal("NoTemplate", (await Read("Off")).GetProperty("state").GetString());
            var first = await Read("Left");
            Assert.Equal("Realized", first.GetProperty("state").GetString());
            Assert.Equal("Local", first.GetProperty("baseSource").GetString());
            Assert.DoesNotContain("Private", first.GetRawText());
            var nodes = first.GetProperty("nodes").EnumerateArray().ToList();
            Assert.Equal(new[] { "Border", "StackPanel", "TextBlock", "ContentPresenter" },
                nodes.Select(n => n.GetProperty("type").GetString()));
            Assert.Equal(new int?[] { null, 0, 1, 1 }, nodes.Select(n => n.GetProperty("parentIndex").Deserialize<int?>()));
            Assert.Equal("PART_Shell", nodes[0].GetProperty("name").GetString());
            Assert.True(nodes[0].GetProperty("hasPartPrefix").GetBoolean());
            string old = nodes[0].GetProperty("elementId").GetString()!;
            right.Visibility = Visibility.Visible;
            panel.UpdateLayout();
            Assert.Equal("Realized", (await Read("Right")).GetProperty("state").GetString());
            left.Template = ButtonParts();
            panel.UpdateLayout();
            var replacement = await Read("Left");
            Assert.Equal(JsonValueKind.Null, replacement.GetProperty("nodes")[0].GetProperty("elementId").ValueKind);
            var stale = await client.Tool("get_applied_styles", new { targetId, elementId = old }, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
        });
    }
}
