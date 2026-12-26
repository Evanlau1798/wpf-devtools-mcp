using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class StyleProbe : ICommand
    {
        public int Comparisons;
        public int Reads;
        public int Queries;
        public string Message { get { Reads++; return "Bound"; } }
        public string Alternate { get { Reads++; return "Selected"; } }
        public ICommand Action { get { Reads++; return this; } }
        public override bool Equals(object? obj) { Comparisons++; return ReferenceEquals(this, obj); }
        public override int GetHashCode() => 1;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) { Queries++; return true; }
        public void Execute(object? parameter) => throw new InvalidOperationException();
    }

    private static Style BoundStyle(StyleProbe condition, bool button = false)
    {
        var dp = button ? ButtonBase.CommandProperty : TextBlock.TextProperty;
        var style = new Style(button ? typeof(Button) : typeof(TextBlock));
        style.Setters.Add(new Setter(dp, new Binding(button ? "Action" : "Message")));
        style.Triggers.Add(new Trigger
        {
            Property = FrameworkElement.TagProperty, Value = condition,
            Setters = { new Setter(dp, new Binding(button ? "Action" : "Alternate")) }
        });
        return style;
    }

    [WpfFact]
    public async Task PassiveStyleBindingsDoNotReevaluateTriggerComparisons()
    {
        var model = new StyleProbe();
        var condition = new StyleProbe();
        var label = new TextBlock { Name = "Caption", Tag = model, Style = BoundStyle(condition) };
        var button = new Button { Name = "Save", Tag = model, Style = BoundStyle(condition, button: true) };
        var group = new StackPanel { DataContext = model, Children = { label, button } };
        await WithPropertyTarget(group, async (client, targetId, elementId) =>
        {
            (int, int, int) Counts() => (condition.Comparisons + model.Comparisons, model.Reads, model.Queries);
            var before = Counts();
            Assert.True(before.Item1 > 0 && before.Item2 > 0 && before.Item3 > 0);
            var catalog = await client.Tool("get_bindings", new { targetId, elementId, recursive = true });
            Assert.Equal(before, Counts());
            Assert.Contains("Message", catalog.GetRawText());
            Assert.Contains("Action", catalog.GetRawText());
            var fields = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            var field = Assert.Single(fields.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            var text = await client.Tool("get_binding", new { targetId, elementId = field });
            Assert.Equal("Message", text.GetProperty("bindingPath").GetString());
            var commands = await client.Tool("get_ui_summary", new { targetId, kind = "commands" });
            var action = Assert.Single(commands.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            await client.Tool("get_interaction_readiness", new { targetId, elementId = action });
            Assert.Equal(before, Counts());

            label.Tag = condition;
            Assert.Equal("Selected", label.Text);
            before = Counts();
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var id = Assert.Single(tree.GetProperty("nodes").EnumerateArray(), n =>
                n.GetProperty("name").GetString() == "Caption").GetProperty("elementId").GetString();
            var chosen = await client.Tool("get_bindings", new { targetId, elementId = id, propertyName = "Text" });
            Assert.Equal("Alternate", chosen.GetProperty("bindings")[0].GetProperty("parts")[0]
                .GetProperty("path").GetString());
            Assert.Equal(before, Counts());
            label.Text = "Local";
            before = Counts();
            var masked = await client.Tool("get_bindings", new { targetId, elementId = id, propertyName = "Text" });
            Assert.Empty(masked.GetProperty("bindings").EnumerateArray());
            Assert.Equal(before, Counts());
        });
    }

    [WpfFact]
    public async Task PassiveStyleBindingsSeparateOnePlainMatchFromRetainedSameLayerExpressions()
    {
        var model = new StyleProbe();
        var parent = new Style(typeof(TextBlock));
        var style = new Style(typeof(TextBlock), parent);
        static Trigger Use(DependencyProperty flag, object value, string path) => new()
        {
            Property = flag, Value = value, Setters = { new Setter(TextBlock.TextProperty, new Binding(path)) }
        };
        parent.Triggers.Add(Use(FrameworkElement.TagProperty, 1, "Message"));
        style.Triggers.Add(Use(FrameworkElement.TagProperty, 2, "Alternate"));
        style.Triggers.Add(Use(UIElement.IsHitTestVisibleProperty, false, "Message"));
        var label = new TextBlock { Name = "Meter", Tag = 1, Style = style };
        var panel = new StackPanel { DataContext = model, Children = { label } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var id = Assert.Single(tree.GetProperty("nodes").EnumerateArray(), n =>
                n.GetProperty("name").GetString() == "Meter").GetProperty("elementId").GetString();
            async Task Check(string expected, string? path, bool retained = true)
            {
                Assert.Equal(expected, label.Text);
                var before = (model.Reads, model.Queries, model.Comparisons);
                var read = await client.Tool("get_bindings", new { targetId, elementId = id, propertyName = "Text" });
                Assert.Equal(before, (model.Reads, model.Queries, model.Comparisons));
                Assert.Equal(path == null ? 1 : 0, read.GetProperty("unresolvedExpressions").GetInt32());
                var list = read.GetProperty("bindings").EnumerateArray();
                if (path == null) Assert.Empty(list);
                else Assert.Equal(path, Assert.Single(list).GetProperty("parts")[0].GetProperty("path").GetString());
                Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("toSourceId").ValueKind);
                if (retained)
                    Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("toTargetId").ValueKind);
            }

            await Check("Bound", "Message", retained: false);
            label.Tag = 2;
            await Check("Selected", "Alternate");
            Assert.False(StoredBinding.TryRead(label, TextBlock.TextProperty, out _));
            label.IsHitTestVisible = false;
            await Check("Bound", "Message");
            label.Tag = 1;
            label.IsHitTestVisible = true;
            await Check("Bound", "Message");
        });
    }

    private sealed class EqualCaption : System.Windows.Data.IValueConverter
    {
        internal int Count;
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            Count++;
            return "Equal";
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new InvalidOperationException();
    }

    [WpfTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PassiveStyleBindingsFollowDeclaredPriorityForEqualOutputs(bool basedOn, bool reverse)
    {
        var counter = new EqualCaption();
        var model = new StyleProbe();
        var basis = new Style(typeof(TextBlock));
        var style = basedOn ? new Style(typeof(TextBlock), basis) : basis;
        var first = new Binding(reverse ? "Alternate" : "Message") { Converter = counter };
        var last = new Binding(reverse ? "Message" : "Alternate") { Converter = counter };
        basis.Triggers.Add(new Trigger
        {
            Property = FrameworkElement.TagProperty, Value = 1,
            Setters = { new Setter(TextBlock.TextProperty, first) }
        });
        style.Triggers.Add(new MultiTrigger
        {
            Conditions =
            {
                new Condition(FrameworkElement.TagProperty, 1),
                new Condition(UIElement.IsHitTestVisibleProperty, false)
            },
            Setters = { new Setter(TextBlock.TextProperty, last) }
        });
        var label = new TextBlock { Name = "Same", Tag = 1, Style = style };
        var panel = new StackPanel { DataContext = model, Children = { label } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var elementId = Assert.Single(tree.GetProperty("nodes").EnumerateArray(), n =>
                n.GetProperty("name").GetString() == "Same").GetProperty("elementId").GetString();
            Assert.Equal("Equal", label.Text);
            var held = label.GetBindingExpression(TextBlock.TextProperty)!;
            Assert.Same(first, held.ParentBinding);
            foreach (bool both in new[] { true, false, true })
            {
                label.IsHitTestVisible = !both;
                var expected = both ? last : first;
                Assert.Same(expected, label.GetBindingExpression(TextBlock.TextProperty)!.ParentBinding);
                Assert.Equal(BindingStatus.Active, held.Status);
                Assert.Equal("Equal", label.Text);
                var before = (model.Reads, model.Queries, model.Comparisons, counter.Count);
                Assert.False(StoredBinding.TryRead(label, TextBlock.TextProperty, out var unresolved));
                var read = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Text" });
                Assert.Equal(before, (model.Reads, model.Queries, model.Comparisons, counter.Count));
                Assert.Equal(0, read.GetProperty("unresolvedExpressions").GetInt32());
                var hit = Assert.Single(read.GetProperty("bindings").EnumerateArray());
                Assert.Equal(expected.Path.Path, hit.GetProperty("parts")[0].GetProperty("path").GetString());
                Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("toTargetId").ValueKind);
                Assert.Equal(System.Text.Json.JsonValueKind.Null, read.GetProperty("toSourceId").ValueKind);
            }
        });
    }

    [WpfTheory]
    [InlineData("unknown")]
    [InlineData("reused")]
    [InlineData("inactive")]
    public async Task PassiveStyleBindingsRejectUnprovenHigherCandidate(string kind)
    {
        var model = new StyleProbe();
        var style = new Style(typeof(TextBlock));
        var high = new Binding(kind == "inactive" ? "SpellingError" : "Alternate") { FallbackValue = "Selected" };
        style.Triggers.Add(new Trigger
        {
            Property = FrameworkElement.TagProperty, Value = 1,
            Setters = { new Setter(TextBlock.TextProperty, new Binding("Message")) }
        });
        style.Triggers.Add(new Trigger
        {
            Property = UIElement.IsHitTestVisibleProperty, Value = false,
            Setters = { new Setter(TextBlock.TextProperty, high) }
        });
        if (kind != "inactive")
            style.Triggers.Add(new Trigger
            {
                Property = FrameworkElement.ToolTipProperty, Value = kind == "unknown" ? "text" : 2,
                Setters = { new Setter(TextBlock.TextProperty, kind == "reused" ? high : new Binding("Message")) }
            });
        var field = new TextBlock { Name = "Retained", Tag = 1, ToolTip = 1, Style = style };
        var panel = new StackPanel { DataContext = model, Children = { field } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Equal("Bound", field.Text);
            field.IsHitTestVisible = false;
            Assert.Equal("Selected", field.Text);
            var before = (model.Reads, model.Queries, model.Comparisons);
            var read = await client.Tool("get_bindings", new { targetId, elementId, recursive = true, propertyName = "Text" });
            Assert.Equal(before, (model.Reads, model.Queries, model.Comparisons));
            Assert.Equal(1, read.GetProperty("unresolvedExpressions").GetInt32());
            Assert.Empty(read.GetProperty("bindings").EnumerateArray());
        });
    }

    [WpfFact]
    public async Task PassiveStyleBindingsDoNotGuessBetweenTwoRetainedTriggersInTheSameLayer()
    {
        var style = new Style(typeof(TextBlock));
        foreach (var (tag, path) in new[] { ("a", "Message"), ("b", "Alternate") })
            style.Triggers.Add(new Trigger { Property = FrameworkElement.TagProperty, Value = tag,
                Setters = { new Setter(TextBlock.TextProperty, new Binding(path)) } });
        var field = new TextBlock { Tag = "a", Style = style, Name = "Entry" };
        var panel = new StackPanel { DataContext = new StyleProbe(), Children = { field } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Equal("Bound", field.Text);
            var args = new { targetId, elementId, recursive = true, propertyName = "Text" };
            var before = await client.Tool("get_bindings", args);
            Assert.Equal("Message", before.GetProperty("bindings")[0].GetProperty("parts")[0].GetProperty("path").GetString());
            field.Tag = "b";
            Assert.Equal("Selected", field.Text);
            var after = await client.Tool("get_bindings", args);
            Assert.Empty(after.GetProperty("bindings").EnumerateArray());
            Assert.Equal(1, after.GetProperty("unresolvedExpressions").GetInt32());
            var source = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            Assert.True(source.GetProperty("truncated").GetBoolean());
            Assert.Empty(source.GetProperty("elements").EnumerateArray());
        });
    }

    [WpfFact]
    public void PassiveStyleBindingsNeverReturnAnOlderTriggerWhenInspectionRunsOutOfBudget()
    {
        var style = new Style(typeof(TextBlock));
        for (int i = 0; i <= 1024; i++)
        {
            style.Triggers.Add(new Trigger { Property = FrameworkElement.TagProperty, Value = i,
                Setters = { new Setter(TextBlock.TextProperty,
                    i == 0 ? new Binding("Message") : i == 1024 ? new Binding("Alternate") : "unused") } });
        }
        var field = new TextBlock { DataContext = new StyleProbe(), Tag = 0, Style = style };
        Assert.Equal("Bound", field.Text);
        field.Tag = 1024;
        Assert.Equal("Selected", field.Text);
        Assert.False(StoredBinding.TryRead(field, TextBlock.TextProperty, out var ambiguous));
        Assert.Null(ambiguous);
    }

    [WpfFact]
    public async Task PassiveStyleBindingsIdentifyUnresolvedStorageAndTemplateTargetsSeparately()
    {
        var panel = new StackPanel { DataContext = new StyleProbe() };
        var resource = new TextBlock { Name = "Themed" };
        resource.Resources.Add("Caption", "ResourceValue");
        resource.SetResourceReference(TextBlock.TextProperty, "Caption");
        Assert.True(DependencyPropertyHelper.GetValueSource(resource, TextBlock.TextProperty).IsExpression);
        panel.Children.Add(resource);
        var template = new FrameworkElementFactory(typeof(TextBlock));
        template.SetBinding(TextBlock.TextProperty, new Binding("Message"));
        var host = new Button { Template = new ControlTemplate(typeof(Button)) { VisualTree = template } };
        panel.Children.Add(host);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Equal("ResourceValue", resource.Text);
            var read = await client.Tool("get_bindings", new
                { targetId, elementId, recursive = true, propertyName = "TextBlock.Text" });
            Assert.DoesNotContain("ResourceValue", read.GetRawText());
            Assert.Equal(1, read.GetProperty("unresolvedExpressions").GetInt32());
            var actual = Assert.Single(read.GetProperty("bindings").EnumerateArray());
            Assert.Equal("Message", actual.GetProperty("parts")[0].GetProperty("path").GetString());
            var summary = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            Assert.True(summary.GetProperty("truncated").GetBoolean());
        });
    }
}
