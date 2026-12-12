using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class ContextModel : ICommand
    {
        internal int Gets, Comparisons, Formats, Executes;
        public string Label { get { Gets++; return "SyntheticSecret"; } }
        public int Cost { get { Gets++; throw new NotSupportedException(); } }
        public ICommand Save { get { Gets++; return this; } }
        public string this[int index] { get { Gets++; throw new NotSupportedException(); } }
        public static string Static => throw new InvalidOperationException();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) { Executes++; return true; }
        public void Execute(object? parameter) => Executes++;
        public override int GetHashCode() => 1;
        public override bool Equals(object? other) { Comparisons++; return ReferenceEquals(this, other); }
        public override string ToString() { Formats++; return "SyntheticSecret"; }
        internal (int, int, int, int) Counts() => (Gets, Comparisons, Formats, Executes);
    }

    [WpfFact]
    public async Task ViewModelFollowsTheLogicalParentPastAVisualOverrideAndDistinguishesSameObjectLocalValues()
    {
        var data = new ContextModel();
        var other = new ContextModel();
        var field = new TextBlock { Name = "Selected" };
        field.SetBinding(TextBlock.TextProperty, new Binding("Label"));
        var host = new ContentControl
        {
            Name = "Host", Content = field,
            Template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ContentControl">
                  <Border x:Name="Wrapper"><ContentPresenter x:Name="Presenter"/></Border>
                </ControlTemplate>
                """)
        };
        var panel = new StackPanel { Name = "Form", DataContext = data, Children = { host } };
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            var border = (Border)host.Template.FindName("Wrapper", host);
            border.DataContext = other;
            Assert.Same(other, ((FrameworkElement)VisualTreeHelper.GetParent(field)).DataContext);
            Assert.Same(data, field.DataContext);
            async Task<string> Locate()
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
                return Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                    n => n.GetProperty("name").GetString() == "Selected").GetProperty("elementId").GetString()!;
            }
            var elementId = await Locate();
            var before = (data.Counts(), other.Counts());
            var result = await client.Tool("get_viewmodel", new { targetId, elementId });
            Assert.DoesNotContain("SyntheticSecret", result.GetRawText());
            Assert.False(result.GetProperty("sourceEvaluated").GetBoolean());
            var chain = result.GetProperty("chain").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Selected", "Host", "Form" }, chain.Take(3).Select(x => x.GetProperty("name").GetString()));
            Assert.Equal("Window", chain[^1].GetProperty("type").GetString());
            Assert.Equal("Logical", chain[0].GetProperty("parentKind").GetString());
            Assert.Equal("Inherited", chain[1].GetProperty("baseSource").GetString());
            Assert.Equal("Local", chain[2].GetProperty("baseSource").GetString());
            Assert.All(chain.Take(3), x => Assert.Equal(0, x.GetProperty("contextIndex").GetInt32()));
            Assert.EndsWith("ContextModel", chain[0].GetProperty("dataType").GetString());
            var props = result.GetProperty("properties").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Cost", "Label", "Save" }, props.Select(p => p.GetProperty("name").GetString()));
            Assert.True(props[2].GetProperty("commandType").GetBoolean());
            Assert.Equal(before, (data.Counts(), other.Counts()));

            host.DataContext = data;
            var local = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = "Cost" });
            Assert.Equal("Local", local.GetProperty("chain")[1].GetProperty("baseSource").GetString());
            Assert.Equal("Cost", Assert.Single(local.GetProperty("properties").EnumerateArray()).GetProperty("name").GetString());
            host.DataContext = null;
            var stale = await client.Tool("get_viewmodel", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            elementId = await Locate();
            var cleared = await client.Tool("get_viewmodel", new { targetId, elementId });
            Assert.Equal("Null", cleared.GetProperty("chain")[0].GetProperty("dataState").GetString());
            Assert.Equal("Local", cleared.GetProperty("chain")[1].GetProperty("baseSource").GetString());
            Assert.Empty(cleared.GetProperty("properties").EnumerateArray());
        });
    }

    [WpfFact]
    public async Task ViewModelResolvesThePresenterForGeneratedContentAndRejectsARecycledRow()
    {
        var a = new ContextModel();
        var b = new ContextModel();
        var host = new ContentControl { Name = "Item", Content = b };
        host.ContentTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <TextBlock x:Name="ItemTitle" Text="{Binding Label}"/>
            </DataTemplate>
            """);
        var panel = new StackPanel { Name = "Form", DataContext = a, Children = { host } };
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            async Task<string> Field()
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
                // The template name need not be a local Name value in the visual tree.
                return Assert.Single(tree.GetProperty("nodes").EnumerateArray()).GetProperty("elementId").GetString()!;
            }
            string elementId = await Field();
            var before = (a.Counts(), b.Counts());
            var result = await client.Tool("get_viewmodel", new { targetId, elementId });
            var chain = result.GetProperty("chain");
            Assert.Equal("Visual", chain[0].GetProperty("parentKind").GetString());
            Assert.Equal("ContentPresenter", chain[1].GetProperty("type").GetString());
            Assert.Equal("Local", chain[1].GetProperty("baseSource").GetString());
            Assert.Equal(0, chain[1].GetProperty("contextIndex").GetInt32());
            Assert.NotEqual(0, chain[2].GetProperty("contextIndex").GetInt32());
            Assert.Equal(before, (a.Counts(), b.Counts()));
            host.Content = a;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var stale = await client.Tool("get_viewmodel", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            var renewed = await client.Tool("get_viewmodel", new { targetId, elementId = await Field() });
            Assert.Equal(0, renewed.GetProperty("chain")[2].GetProperty("contextIndex").GetInt32());
        });
    }

    [WpfFact]
    public async Task ViewModelReportsAContextExpressionWithoutAssertingThatOtherBindingsUseIt()
    {
        var row = new ContextModel();
        var panel = new StackPanel { Name = "Form", Tag = row };
        panel.SetBinding(FrameworkElement.DataContextProperty, new Binding("Tag") { RelativeSource = RelativeSource.Self });
        var button = new Button { Name = "Action" };
        panel.Children.Add(button);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var before = row.Counts();
            var info = await client.Tool("get_viewmodel", new { targetId, elementId });
            var entry = info.GetProperty("chain")[0];
            Assert.True(entry.GetProperty("isExpression").GetBoolean());
            Assert.Equal("Local", entry.GetProperty("baseSource").GetString());
            Assert.Equal("RelativeSource.Self", entry.GetProperty("sourceKind").GetString());
            Assert.Equal("Tag", entry.GetProperty("path").GetString());
            var missing = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = "label" });
            Assert.Empty(missing.GetProperty("properties").EnumerateArray());
            var invalid = await client.Tool("get_viewmodel", new { targetId, elementId = "bad" }, success: false);
            Assert.Equal("InvalidElement", invalid.GetProperty("code").GetString());
            var summary = await client.Tool("get_ui_summary", new { targetId });
            var buttonId = Assert.Single(summary.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            var stale = await client.Tool("get_viewmodel", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            var active = await client.Tool("get_viewmodel", new { targetId, elementId = buttonId });
            Assert.Equal("Action", active.GetProperty("chain")[0].GetProperty("name").GetString());
            Assert.Equal(before, row.Counts());
        });
    }

    [WpfFact]
    public async Task ViewModelLimitsPropertyListsButAllowsAnExactFilterAndRejectsDeepChains()
    {
        var panel = new StackPanel { Name = "Form", DataContext = new Button() };
        var field = new TextBlock { Name = "Deep" };
        FrameworkElement content = field;
        for (var i = 0; i < 70; i++) content = new Border { Child = content };
        panel.Children.Add(content);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var all = await client.Tool("get_viewmodel", new { targetId, elementId });
            Assert.True(all.GetProperty("propertiesTruncated").GetBoolean());
            Assert.Equal(64, all.GetProperty("properties").GetArrayLength());
            var one = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = "Width" });
            Assert.False(one.GetProperty("propertiesTruncated").GetBoolean());
            var width = Assert.Single(one.GetProperty("properties").EnumerateArray());
            Assert.Equal("Width", width.GetProperty("name").GetString());
            Assert.Equal("Double", width.GetProperty("propertyType").GetString());
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var deep = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                n => n.GetProperty("name").GetString() == "Deep").GetProperty("elementId").GetString();
            var fail = await client.Tool("get_viewmodel", new { targetId, elementId = deep }, success: false);
            Assert.Equal("ViewModelLimit", fail.GetProperty("code").GetString());
            Assert.False(fail.TryGetProperty("chain", out _));
        });
    }

    [WpfFact]
    public async Task ViewModelDoesNotExposeIndexKeysOrFollowAnUnrelatedBindingSource()
    {
        var data = new ContextModel();
        var panel = new StackPanel { Name = "Section" };
        var source = new Dictionary<string, ContextModel> { ["SyntheticSecret"] = data };
        panel.SetBinding(FrameworkElement.DataContextProperty, new Binding("[SyntheticSecret]") { Source = source });
        var secret = new PasswordBox { Name = "Password" };
        panel.Children.Add(secret);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Same(data, panel.DataContext);
            var before = data.Counts();
            var result = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = "Save" });
            Assert.DoesNotContain("SyntheticSecret", result.GetRawText());
            Assert.DoesNotContain("Dictionary", result.GetRawText());
            var entry = result.GetProperty("chain")[0];
            Assert.Equal("Source", entry.GetProperty("sourceKind").GetString());
            Assert.True(Assert.Single(result.GetProperty("properties").EnumerateArray()).GetProperty("commandType").GetBoolean());
            var invalid = await client.Tool("get_viewmodel", new { targetId, elementId, propertyName = " " }, success: false);
            Assert.Equal("InvalidPropertyName", invalid.GetProperty("code").GetString());
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "PasswordBox" });
            var node = Assert.Single(tree.GetProperty("nodes").EnumerateArray());
            Assert.True(!node.TryGetProperty("elementId", out var key) || key.GetString() == null);
            Assert.Equal(before, data.Counts());
        });
    }

    [WpfFact]
    public void ViewModelRequiresOneNonrecursiveElementAndHandlesCancellation()
    {
        var window = CreateWindow();
        try
        {
            var id = Guid.NewGuid().ToString("N");
            Assert.True(new PropertyQuery(null).Valid("viewModel", id));
            Assert.False(new PropertyQuery(null, true).Valid("viewModel", id));
            Assert.False(new PropertyQuery(null).Valid("viewModel", null));
            Assert.False(new PropertyQuery(new string('X', 513)).Valid("viewModel", id));
            Assert.Throws<OperationCanceledException>(() => new WindowInspection(window)
                .Diagnose("viewModel", id, new(null), new CancellationToken(true)));
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task ViewModelKeepsTheWireLimitWhenMetadataNeedsEscaping()
    {
        var item = new ModelProperty("Name", new string('名', 500), "String", true, false, false);
        var model = new ViewModelInfo([], Enumerable.Repeat(item, 64).ToArray(), false);
        using var pipe = new System.IO.MemoryStream();
        var response = new InspectionResponse(3, Guid.NewGuid(), Property: new(ViewModel: model));
        await InspectionProtocol.WriteAsync(pipe, response, default);
        pipe.Position = 0;
        var result = await InspectionProtocol.ReadAsync<InspectionResponse>(pipe, default);
        Assert.Equal("ViewModelLimit", result.Property!.Error);
        Assert.Null(result.Property.ViewModel);
    }
}
