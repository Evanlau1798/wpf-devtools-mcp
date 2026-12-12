using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Animation;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class Probe : IMultiValueConverter
    {
        public int Reads, Conversions, Formats;
        public string Code { get { Reads++; return "PrivateValue"; } }
        public string? Empty => null;
        public string[] Rows { get; } = ["PrivateValue"];
        public int Index => 0;
        public Visibility State => Visibility.Visible;
        public object Convert(object[] values, Type type, object parameter, CultureInfo culture)
        {
            Conversions++;
            return "PrivateValue";
        }
        public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
        public override string ToString() { Formats++; return "PrivateValue"; }
    }

    [WpfFact]
    public async Task PropertyDiagnosisEnumeratesRealExpressionsWithoutReadingAppData()
    {
        var probe = new Probe();
        var edit = new TextBox { Name = "Edit" };
        edit.SetBinding(TextBox.TextProperty, new Binding("Code") { Mode = BindingMode.OneWay });
        var multi = new MultiBinding { Converter = probe };
        multi.Bindings.Add(new Binding("Code"));
        multi.Bindings.Add(new Binding("Empty") { Source = probe });
        var label = new TextBlock { Name = "Composite" };
        label.SetBinding(TextBlock.TextProperty, multi);
        var priority = new PriorityBinding();
        priority.Bindings.Add(new Binding("Missing"));
        priority.Bindings.Add(new Binding("Code"));
        var fallback = new TextBlock { Name = "Preferred" };
        fallback.SetBinding(TextBlock.TextProperty, priority);
        var combo = new ComboBox { Name = "Choice" };
        combo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Rows"));
        combo.SetBinding(Selector.SelectedIndexProperty, new Binding("Index") { Mode = BindingMode.OneWay });
        combo.SetBinding(UIElement.VisibilityProperty, new Binding("State"));
        var action = new Button { Name = "Apply" };
        action.SetBinding(ButtonBase.CommandProperty, new Binding("MissingAction"));
        var password = new PasswordBox { Name = "PrivateName" };
        password.SetBinding(UIElement.IsEnabledProperty, new Binding("PrivateMember"));
        var panel = new StackPanel { Name = "Group", DataContext = probe,
            Children = { edit, label, fallback, combo, action, password } };

        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.True(probe.Reads > 0 && probe.Conversions > 0);
            var before = (probe.Reads, probe.Conversions, probe.Formats);
            var single = await client.Tool("get_bindings", new { targetId, elementId });
            Assert.Empty(single.GetProperty("bindings").EnumerateArray());
            var scan = await client.Tool("get_bindings", new { targetId, elementId, recursive = true });
            Assert.False(scan.GetProperty("sourceEvaluated").GetBoolean());
            Assert.DoesNotContain("Private", scan.GetRawText());
            Assert.True(scan.GetProperty("skippedBranches").GetInt32() >= 1);
            var found = scan.GetProperty("bindings").EnumerateArray().ToArray();
            JsonElement Parts(string name, string property) => Assert.Single(found, x =>
                x.GetProperty("name").GetString() == name &&
                x.GetProperty("propertyName").GetString() == property).GetProperty("parts");
            Assert.Equal("OneWay", Parts("Edit", "Text")[0].GetProperty("mode").GetString());
            Assert.Equal("Rows", Parts("Choice", "ItemsSource")[0].GetProperty("path").GetString());
            Assert.Equal("Index", Parts("Choice", "SelectedIndex")[0].GetProperty("path").GetString());
            Assert.Equal("State", Parts("Choice", "Visibility")[0].GetProperty("path").GetString());
            Assert.Equal("PathError", Parts("Apply", "Command")[0].GetProperty("status").GetString());
            var composite = Parts("Composite", "Text");
            Assert.Equal("MultiBinding", composite[0].GetProperty("kind").GetString());
            Assert.True(composite[0].GetProperty("hasConverter").GetBoolean());
            Assert.Equal(0, composite[1].GetProperty("parentIndex").GetInt32());
            Assert.Equal("Active", composite[2].GetProperty("status").GetString());
            Assert.Equal("Source", composite[2].GetProperty("sourceKind").GetString());
            var preferred = Parts("Preferred", "Text");
            Assert.Equal("PriorityBinding", preferred[0].GetProperty("kind").GetString());
            Assert.Equal("PathError", preferred[1].GetProperty("status").GetString());
            Assert.True(preferred[2].GetProperty("activeChild").GetBoolean());
            Assert.Equal("Code", preferred[2].GetProperty("path").GetString());
            var scoped = await client.Tool("get_bindings", new { targetId, propertyName = "TextBox.Text", recursive = true });
            Assert.Single(scoped.GetProperty("bindings").EnumerateArray());
            Assert.Equal(before, (probe.Reads, probe.Conversions, probe.Formats));
            panel.DataContext = new Probe();
            var stale = await client.Tool("get_bindings", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
        });
    }

    private sealed class DerivedPanel : StackPanel
    {
        static DerivedPanel() => WidthProperty.OverrideMetadata(typeof(DerivedPanel),
            new FrameworkPropertyMetadata(74d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    }

    [WpfFact]
    public async Task PropertyDiagnosisSeparatesMetadataFromCurrentValueAndIndependentModifiers()
    {
        var panel = new DerivedPanel { Name = "Group" };
        Grid.SetRow(panel, 2);
        var style = new Style(typeof(DerivedPanel));
        style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 101d));
        style.Triggers.Add(new Trigger { Property = FrameworkElement.TagProperty, Value = "Trigger",
            Setters = { new Setter(FrameworkElement.WidthProperty, 102d) } });
        panel.Style = style;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Task<JsonElement> Read(string propertyName) =>
                client.Tool("get_dp_value_source", new { targetId, elementId, propertyName });
            Task<JsonElement> Meta(string propertyName) =>
                client.Tool("get_dp_metadata", new { targetId, elementId, propertyName });
            var metadata = (await Meta("FrameworkElement.Width")).GetProperty("metadata");
            Assert.Equal("DerivedPanel", metadata.GetProperty("targetType").GetString());
            Assert.Equal("Double", metadata.GetProperty("propertyType").GetString());
            Assert.True(metadata.GetProperty("affectsMeasure").GetBoolean());
            Assert.Equal(74d, metadata.GetProperty("defaultValue").GetDouble());
            Assert.True((await Meta("ActualWidth")).GetProperty("metadata").GetProperty("readOnly").GetBoolean());
            Assert.True((await Meta("Grid.Row")).GetProperty("metadata").GetProperty("attached").GetBoolean());
            Assert.Equal(2, (await Read("Grid.Row")).GetProperty("value").GetInt32());
            Assert.Equal("Style", (await Read("Width")).GetProperty("baseSource").GetString());
            panel.Tag = "Trigger";
            Assert.Equal("StyleTrigger", (await Read("Width")).GetProperty("baseSource").GetString());
            panel.Width = 103;
            var local = await Read("Width");
            Assert.Equal("Local", local.GetProperty("baseSource").GetString());
            Assert.Equal(103d, local.GetProperty("value").GetDouble());
            panel.ClearValue(FrameworkElement.WidthProperty);
            Assert.Equal(102d, (await Read("Width")).GetProperty("value").GetDouble());
            panel.SetBinding(UIElement.OpacityProperty, new Binding("Width")
                { Source = new Border { Width = .8 }, Mode = BindingMode.OneWay });
            panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.4, .4, TimeSpan.FromSeconds(20)));
            var animated = await Read("Opacity");
            Assert.True(animated.GetProperty("isAnimated").GetBoolean());
            Assert.True(animated.GetProperty("isExpression").GetBoolean());
            Assert.Equal(.4, animated.GetProperty("value").GetDouble(), 4);
            foreach (var invalid in new[] { "", "Button.Width", "Text", "Password", "GetType", "width" })
            {
                var failure = await client.Tool("get_dp_metadata", new { targetId, elementId,
                    propertyName = invalid }, success: false);
                Assert.Equal("UnsupportedProperty", failure.GetProperty("code").GetString());
            }
            var mismatch = await client.Tool("get_dp_value_source", new { targetId = "wrong",
                elementId, propertyName = "Width" }, success: false);
            Assert.Equal("StaleTarget", mismatch.GetProperty("code").GetString());
            panel.DataContext = "replacement";
            await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Width" }, success: false);
        });
    }

    [WpfFact]
    public async Task PropertyDiagnosisDistinguishesValidationAndUnboundTargetsAndBoundsReplies()
    {
        var panel = new StackPanel { Name = "Group" };
        var field = new TextBox { Name = "Entry", DataContext = new Probe() };
        panel.Children.Add(field);
        var expression = field.SetBinding(TextBox.TextProperty, new Binding("Code") { Mode = BindingMode.OneWay });
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            var page = await client.Tool("get_visual_tree", new { targetId, filter = "TextBox" });
            var elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            Validation.MarkInvalid(expression, new ValidationError(new ExceptionValidationRule(), expression,
                "PrivateValidationMessage", null));
            Task<JsonElement> Current() => client.Tool("get_bindings", new { targetId, elementId, propertyName = "Text" });
            var result = await Current();
            Assert.DoesNotContain("Private", result.GetRawText());
            Assert.True(result.GetProperty("bindings")[0].GetProperty("parts")[0].GetProperty("hasValidationError").GetBoolean());
            Validation.ClearInvalid(expression);
            Assert.False((await Current()).GetProperty("bindings")[0].GetProperty("parts")[0]
                .GetProperty("hasValidationError").GetBoolean());
            var text = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Text" });
            Assert.DoesNotContain("Private", text.GetRawText());
            Assert.Equal("Withheld", text.GetProperty("valueState").GetString());
            BindingOperations.ClearBinding(field, TextBox.TextProperty);
            Assert.Empty((await Current()).GetProperty("bindings").EnumerateArray());
            var many = new MultiBinding { Converter = new Probe(), Mode = BindingMode.OneWay };
            for (int i = 0; i < 65; i++) many.Bindings.Add(new Binding("Code"));
            field.SetBinding(TextBox.TextProperty, many);
            var limited = await client.Tool("get_bindings", new { targetId, elementId }, success: false);
            Assert.Equal("BindingLimit", limited.GetProperty("code").GetString());
            Assert.False(limited.TryGetProperty("bindings", out _));
            await client.Tool("ping", new { targetId });
        });
    }

    [WpfFact]
    public async Task PropertyDiagnosisReportsNullableTypesInheritanceAndCoercionWithoutGuessingTheSource()
    {
        var check = new CheckBox { Name = "Tri", IsThreeState = true, IsChecked = null };
        var slider = new Slider { Name = "Amount", Maximum = 5, Value = 13 };
        var panel = new StackPanel { Name = "Group", FlowDirection = FlowDirection.RightToLeft,
            Children = { check, slider } };
        check.SetBinding(FrameworkElement.TagProperty, new Binding("IsChecked")
            { RelativeSource = RelativeSource.Self });
        await WithPropertyTarget(panel, async (client, targetId, parentId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = parentId, depth = 1 });
            var elementId = tree.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            var metadata = await client.Tool("get_dp_metadata", new { targetId, elementId, propertyName = "IsChecked" });
            Assert.Equal("Boolean?", metadata.GetProperty("metadata").GetProperty("propertyType").GetString());
            var value = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "IsChecked" });
            Assert.Equal("Null", value.GetProperty("valueState").GetString());
            var inherited = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "FlowDirection" });
            Assert.Equal("Inherited", inherited.GetProperty("baseSource").GetString());
            Assert.Equal("RightToLeft", inherited.GetProperty("value").GetString());
            var bindings = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Tag" });
            Assert.Equal("RelativeSource.Self", bindings.GetProperty("bindings")[0].GetProperty("parts")[0]
                .GetProperty("sourceKind").GetString());
            elementId = tree.GetProperty("nodes")[2].GetProperty("elementId").GetString();
            var coerced = await client.Tool("get_dp_value_source", new { targetId, elementId, propertyName = "Value" });
            Assert.True(coerced.GetProperty("isCoerced").GetBoolean());
            Assert.Equal(slider.Value, coerced.GetProperty("value").GetDouble());
        });
    }

    private static async Task WithPropertyTarget(StackPanel panel, Func<Client, string, string, Task> verify)
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var window = CreateWindow();
        window.Content = panel;
        window.UpdateLayout();
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString()!;
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = panel.GetType().Name });
            var elementId = tree.GetProperty("nodes")[0].GetProperty("elementId").GetString()!;
            await verify(client, targetId, elementId);
        }
        finally
        {
            stop.Cancel();
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
