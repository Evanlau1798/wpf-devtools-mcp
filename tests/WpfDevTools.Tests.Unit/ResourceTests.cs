using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class ResourceSentinel
    {
        public int Hashes, Comparisons, Formats;
        public override int GetHashCode() { Hashes++; return "Meter".GetHashCode(); }
        public override bool Equals(object? obj) { Comparisons++; return ReferenceEquals(this, obj); }
        public override string ToString() { Formats++; return "PrivateKey"; }
        public (int, int, int) Counts() => (Hashes, Comparisons, Formats);
    }

    [WpfFact]
    public async Task ResourceChainDistinguishesTheLiveKeyAndDictionaryOrderWithoutExpandingValues()
    {
        var left = new Button { Name = "Left", OverridesDefaultStyle = true };
        var panel = new StackPanel { Children = { left } };
        var first = new ResourceDictionary { { "Meter", 170d } };
        var last = new ResourceDictionary { { "Meter", 170d } };
        panel.Resources.MergedDictionaries.Add(first);
        panel.Resources.MergedDictionaries.Add(last);
        panel.Resources.Add("Meter", 140d);
        left.SetResourceReference(FrameworkElement.WidthProperty, "Meter");
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            async Task<JsonElement> Read()
            {
                var result = await client.Tool("get_resource_chain",
                    new { targetId, elementId, resourceKey = "Meter", propertyName = "Width" });
                Assert.Equal("DynamicResource", result.GetProperty("reference").GetString());
                Assert.False(result.TryGetProperty("reportedResolution", out var _));
                return result;
            }
            Assert.Equal(140d, left.Width);
            var report = await Read();
            var hits = report.GetProperty("chain").EnumerateArray()
                .Where(row => row.GetProperty("containsKey").GetBoolean()).ToArray();
            Assert.Equal(3, hits.Length);
            Assert.Equal("Element", hits[0].GetProperty("layer").GetString());
            Assert.Equal(1, hits[0].GetProperty("distance").GetInt32());
            Assert.Equal(new[] { 1, 0 }, hits.Skip(1).Select(r => r.GetProperty("mergedIndex").GetInt32()));
            string Id(JsonElement row) => row.GetProperty("dictionaryId").GetString()!;
            Assert.Equal(Id(hits[0]), report.GetProperty("firstMatchId").GetString());
            panel.Resources.Remove("Meter");
            Assert.Equal(170d, left.Width);
            Assert.Equal(Id(hits[1]), (await Read()).GetProperty("firstMatchId").GetString());
            panel.Resources.MergedDictionaries.Remove(first);
            panel.Resources.MergedDictionaries.Add(first);
            Assert.Equal(170d, left.Width);
            Assert.Equal(Id(hits[2]), (await Read()).GetProperty("firstMatchId").GetString());
            left.Resources.Add("Meter", 190d);
            Assert.Equal(190d, left.Width);
            var near = await Read();
            var local = near.GetProperty("chain")[0];
            Assert.Equal(0, local.GetProperty("distance").GetInt32());
            Assert.Equal(Id(local), near.GetProperty("firstMatchId").GetString());
            var any = await client.Tool("get_resource_chain", new { targetId, elementId, resourceKey = "Meter" });
            Assert.Equal("NotRequested", any.GetProperty("reference").GetString());
            Assert.Equal(Id(local), any.GetProperty("firstMatchId").GetString());
            var mismatch = await client.Tool("get_resource_chain",
                new { targetId, elementId, resourceKey = "Other", propertyName = "FrameworkElement.Width" });
            Assert.Equal("DifferentKey", mismatch.GetProperty("reference").GetString());
            Assert.DoesNotContain("Meter", mismatch.GetRawText());
            Assert.Equal(JsonValueKind.Null, mismatch.GetProperty("firstMatchId").ValueKind);
            left.Width = 190d;
            var replaced = await client.Tool("get_resource_chain",
                new { targetId, elementId, resourceKey = "Meter", propertyName = "Width" });
            Assert.Equal("Unknown", replaced.GetProperty("reference").GetString());
            Assert.Equal("Unknown", replaced.GetProperty("resolution").GetString());
            Assert.Equal(Id(local), replaced.GetProperty("firstMatchId").GetString());
        });
    }

    [WpfFact]
    public async Task ResourceChainCannotInferStaticReferencesFromALocalValueOrExecuteKeyMethods()
    {
        var panel = (StackPanel)XamlReader.Parse("""
            <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="clr-namespace:System;assembly=mscorlib">
              <StackPanel.Resources><sys:Double x:Key="Meter">140</sys:Double></StackPanel.Resources>
              <Button Name="Left" Width="{StaticResource Meter}"/>
              <Button Name="Right" Width="140"/>
            </StackPanel>
            """);
        var key = new ResourceSentinel();
        panel.Resources.Add(key, "PrivateValue");
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var ids = await AppearanceIds(client, targetId);
            foreach (var elementId in ids.Values)
            {
                var before = key.Counts();
                var report = await client.Tool("get_resource_chain",
                    new { targetId, elementId, resourceKey = "Meter", propertyName = "Width" });
                Assert.Equal(before, key.Counts());
                Assert.Equal("Unknown", report.GetProperty("reference").GetString());
                Assert.Equal("Unknown", report.GetProperty("declaration").GetString());
                Assert.DoesNotContain("Private", report.GetRawText());
            }
        });
    }

    [WpfFact]
    public async Task ResourceChainOrdersStylesTemplatesAndThemeAndObeysTheAncestorBoundary()
    {
        var basis = new Style(typeof(Button));
        basis.Resources.Add("Meter", 204d);
        var style = new Style(typeof(Button), basis);
        style.Resources.Add("Meter", 203d);
        var template = ButtonParts();
        template.Resources.Add("Meter", 205d);
        var left = new TriggerThemeButton { Name = "Left", Style = style, Template = template };
        left.SetResourceReference(FrameworkElement.MinWidthProperty, "Meter");
        var panel = new StackPanel { Children = { left } };
        panel.Resources.Add("Meter", 206d);
        var right = new ResourceBoundary { Name = "Right" };
        panel.Children.Add(right);
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var ids = await AppearanceIds(client, targetId);
            Assert.Equal(203d, left.MinWidth);
            var report = await client.Tool("get_resource_chain",
                new { targetId, elementId = ids["Left"], resourceKey = "Meter", propertyName = "MinWidth" });
            var hits = report.GetProperty("chain").EnumerateArray()
                .Where(row => row.GetProperty("containsKey").GetBoolean()).ToArray();
            Assert.Equal(new[] { "Style", "Style", "Template", "Theme", "Element" },
                hits.Select(r => r.GetProperty("layer").GetString()));
            Assert.Equal(1, hits[1].GetProperty("styleDepth").GetInt32());
            left.Style = null;
            Assert.Equal(205d, left.MinWidth);
            left.Template = null;
            Assert.Equal(207d, left.MinWidth);
            var theme = await client.Tool("get_resource_chain",
                new { targetId, elementId = ids["Left"], resourceKey = "Meter" });
            Assert.Equal(hits[3].GetProperty("dictionaryId").GetString(), theme.GetProperty("firstMatchId").GetString());
            var skipped = await client.Tool("get_resource_chain",
                new { targetId, elementId = ids["Right"], resourceKey = "Meter" });
            Assert.Equal("SkipAll", skipped.GetProperty("boundary").GetString());
            Assert.DoesNotContain(skipped.GetProperty("chain").EnumerateArray(),
                r => r.GetProperty("containsKey").GetBoolean());
        });
    }

    [WpfFact]
    public void ResourceChainIncludesPageTemplateBeforeWindowAndKeepsNestedMergeParents()
    {
        var window = CreateWindow();
        try
        {
            window.Resources.Add("Meter", 100d);
            var template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Page">
                  <Border/>
                </ControlTemplate>
                """);
            var parent = new ResourceDictionary();
            parent.MergedDictionaries.Add(new ResourceDictionary { { "Meter", 118d } });
            template.Resources.MergedDictionaries.Add(parent);
            var page = new Page { Template = template };
            window.Content = page;
            window.UpdateLayout();
            Assert.Equal(118d, page.FindResource("Meter"));
            var inspection = new WpfDevTools.Inspector.WindowInspection(window);
            var id = Assert.Single(inspection.VisualTree(null, new(Filter: "Page"), default).Page!.Nodes).ElementId;
            Assert.NotNull(id);
            var query = new WpfDevTools.Inspector.PropertyQuery(null, ResourceKey: "Meter");
            var result = inspection.Diagnose("resources", id, query, default);
            Assert.Null(result.Error);
            var rows = result.Resources!.Chain;
            var hits = rows.Where(r => r.ContainsKey).ToArray();
            Assert.Equal(new[] { "Template", "Element" }, hits.Select(row => row.Layer));
            var mid = rows[hits[0].ParentIndex!.Value];
            Assert.Equal(0, mid.MergedIndex);
            Assert.Null(rows[mid.ParentIndex!.Value].ParentIndex);
            Assert.NotEqual(mid.DictionaryId, hits[0].DictionaryId);
            Assert.False(query.Valid("styles", id));
            Assert.False(query.Valid("resources", null));
            Assert.False((query with { Recursive = true }).Valid("resources", id));
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public void ResourceChainFindsTheRealizedItemsPanelTemplateBeforeTheOwner()
    {
        var window = CreateWindow();
        try
        {
            var panelTemplate = (ItemsPanelTemplate)XamlReader.Parse("""
                <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                  <StackPanel/>
                </ItemsPanelTemplate>
                """);
            panelTemplate.Resources.Add("Metric", 87d);
            var items = new ItemsControl { ItemsPanel = panelTemplate };
            items.Template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    TargetType="ItemsControl"><ItemsPresenter/></ControlTemplate>
                """);
            items.Resources.Add("Metric", 93d);
            items.Items.Add("Item");
            window.Content = items;
            window.UpdateLayout();
            var host = Assert.IsType<ItemsPresenter>(System.Windows.Media.VisualTreeHelper.GetChild(items, 0));
            var panel = Assert.IsType<StackPanel>(System.Windows.Media.VisualTreeHelper.GetChild(host, 0));
            var inspection = new WpfDevTools.Inspector.WindowInspection(window);
            var rows = inspection.VisualTree(null, new(PageSize: 64), default).Page!.Nodes;
            var query = new WpfDevTools.Inspector.PropertyQuery(null, ResourceKey: "Metric");
            Assert.Equal(93d, items.TryFindResource("Metric"));
            foreach (FrameworkElement element in new FrameworkElement[] { host, panel })
            {
                Assert.Equal(87d, element.TryFindResource("Metric"));
                var id = Assert.Single(rows, r => r.Type == element.GetType().Name).ElementId;
                Assert.NotNull(id);
                var result = inspection.Diagnose("resources", id, query, default);
                Assert.Null(result.Error);
                var hits = result.Resources!.Chain.Where(r => r.ContainsKey).ToArray();
                Assert.Equal(new[] { "Template", "Element" }, hits.Select(r => r.Layer));
                Assert.Equal(element == host ? 0 : 1, hits[0].Distance);
            }
        }
        finally { window.Close(); }
    }

    private sealed class ResourceScope : StackPanel
    {
        internal ResourceScope(InheritanceBehavior behavior) => InheritanceBehavior = behavior;
    }

    [WpfTheory]
    [InlineData(InheritanceBehavior.Default, false, null)]
    [InlineData(InheritanceBehavior.SkipAllNow, true, "SkipAll")]
    [InlineData(InheritanceBehavior.SkipAllNext, false, "SkipAll")]
    [InlineData(InheritanceBehavior.SkipToThemeNow, true, "SkipToTheme")]
    [InlineData(InheritanceBehavior.SkipToThemeNext, false, "SkipToTheme")]
    [InlineData(InheritanceBehavior.SkipToAppNow, true, "SkipToApp")]
    [InlineData(InheritanceBehavior.SkipToAppNext, false, "SkipToApp")]
    public void ResourceChainMatchesLookupAtTheStartAndAcrossAnInheritanceBoundary(
        InheritanceBehavior behavior, bool skipNow, string? boundary)
    {
        var window = CreateWindow();
        try
        {
            var parent = new StackPanel();
            var scope = new ResourceScope(behavior);
            var child = new Button { OverridesDefaultStyle = true };
            scope.Resources.Add("OwnMeter", 40d);
            parent.Resources.Add("OwnMeter", 60d);
            parent.Resources.Add("OuterMeter", 70d);
            scope.Children.Add(child);
            parent.Children.Add(scope);
            window.Content = parent;
            window.UpdateLayout();

            var inspection = new WpfDevTools.Inspector.WindowInspection(window);
            var page = inspection.VisualTree(null, new(PageSize: 64), default).Page!;
            Check(scope, true);
            Check(child, false);

            void Check(FrameworkElement selected, bool atStart)
            {
                var id = Assert.Single(page.Nodes, n => n.Type == selected.GetType().Name).ElementId;
                Assert.NotNull(id);
                foreach (string key in new[] { "OwnMeter", "OuterMeter" })
                {
                    var expected = selected.TryFindResource(key);
                    var query = new WpfDevTools.Inspector.PropertyQuery(null, ResourceKey: key);
                    var report = inspection.Diagnose("resources", id, query, default);
                    Assert.Null(report.Error);
                    var result = report.Resources!;
                    // FindResourceInTree checks SkipNow on entry into a parent, not on the initial node.
                    bool searchAll = boundary == null || atStart && skipNow;
                    if (searchAll) Assert.Contains(result.Boundary, new[] { "NoApplication", "Application" });
                    else Assert.Equal(boundary, result.Boundary);
                    var hits = result.Chain.Where(r => r.ContainsKey).ToArray();
                    if (expected == null) Assert.Empty(hits);
                    else
                    {
                        Assert.Equal(key == "OwnMeter" ? 40d : 70d, expected);
                        Assert.Equal((atStart ? 0 : 1) + (key == "OwnMeter" ? 0 : 1), hits[0].Distance);
                        Assert.Equal(searchAll && key == "OwnMeter" ? 2 : 1, hits.Length);
                    }
                }
            }
        }
        finally { window.Close(); }
    }

    private sealed class ResourceBoundary : Button
    {
        internal ResourceBoundary() => InheritanceBehavior = InheritanceBehavior.SkipAllNext;
    }

    [WpfFact]
    public async Task ResourceChainMatchesBlankAndEmptyKeysExactlyAsWpfDoes()
    {
        var button = new Button { Name = "Left", OverridesDefaultStyle = true };
        var panel = new StackPanel { Children = { button } };
        button.Resources.Add(" ", 41d);
        panel.Resources.Add("", 42d);
        panel.Resources.Add(new string('\t', 256), 43d);
        button.SetResourceReference(FrameworkElement.WidthProperty, " ");
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            Assert.Equal(41d, button.Width);
            foreach (var (resourceKey, value, distance) in new[]
                { (" ", 41d, 0), ("", 42d, 1), (new string('\t', 256), 43d, 1), ("  ", (double?)null, -1) })
            {
                Assert.Equal(value, button.TryFindResource(resourceKey));
                var report = await client.Tool("get_resource_chain",
                    new { targetId, elementId, resourceKey, propertyName = "Width" });
                Assert.Equal(distance == 0 ? "DynamicResource" : "DifferentKey",
                    report.GetProperty("reference").GetString());
                var hits = report.GetProperty("chain").EnumerateArray()
                    .Where(row => row.GetProperty("containsKey").GetBoolean());
                if (distance < 0) Assert.Empty(hits);
                else Assert.Equal(distance, Assert.Single(hits).GetProperty("distance").GetInt32());
            }
        });
    }

    [WpfFact]
    public async Task ResourceChainRejectsInvalidStaleAndExcessiveRequestsWithoutReturningAChain()
    {
        var left = new Button { Name = "Left", OverridesDefaultStyle = true };
        var panel = new StackPanel { Children = { left } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            async Task Fails(string code, string key, string? dp = null)
            {
                var r = await client.Tool("get_resource_chain",
                    new { targetId, elementId, resourceKey = key, propertyName = dp }, false);
                Assert.Equal(code, r.GetProperty("code").GetString());
                Assert.False(r.TryGetProperty("chain", out JsonElement _));
            }
            await Fails("UnsupportedProperty", " ", " ");
            await Fails("InvalidResourceKey", new string('X', 257));
            await Fails("UnsupportedProperty", "Meter", "MissingPropertyForProbe");
            for (int i = 0; i < 128; i++) left.Resources.MergedDictionaries.Add(new ResourceDictionary());
            await Fails("ResourceLimit", "Meter");
            left.DataContext = new object();
            await Fails("StaleElement", "Meter");
        });
    }
}
