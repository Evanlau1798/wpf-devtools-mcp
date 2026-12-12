using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Xml.Linq;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class MeterBorder : Border
    {
        public int GetterReads;
        public string Label { get { GetterReads++; return "PrivateMeter"; } set { } }
    }

    private sealed class AmountSource
    {
        public int Reads;
        public string Caption { get { Reads++; return "PrivateCaption"; } }
    }

    [WpfFact]
    public async Task XamlReconstructsActualContentAndStaticLayoutWithoutSerializingLiveObjects()
    {
        var model = new AmountSource();
        var text = new TextBlock { Name = "Amount", Width = 123.5 };
        text.SetBinding(TextBlock.TextProperty, new Binding("Caption"));
        var meter = new MeterBorder { Child = text, Margin = new Thickness(1, 2, 3, 4) };
        var panel = new StackPanel { DataContext = model, Name = "Form", Orientation = Orientation.Horizontal,
            Children = { meter, new Button { Name = "Save", Content = "PrivateButton" },
                new PasswordBox { Name = "PrivateControl", Password = "PrivatePassword" } } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            Assert.Equal("PrivateCaption", text.Text);
            var before = (meter.GetterReads, model.Reads);
            var result = await client.Tool("serialize_to_xaml", new { targetId, elementId });
            Assert.DoesNotContain("Private", result.GetRawText());
            Assert.Equal("runtimeReconstruction", result.GetProperty("projection").GetString());
            var fragment = result.GetProperty("xaml").GetString()!;
            XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var root = XElement.Parse(fragment);
            Assert.Equal(ns + "StackPanel", root.Name);
            Assert.Equal("Form", root.Attribute("Name")?.Value);
            Assert.Equal("Horizontal", root.Attribute("Orientation")?.Value);
            Assert.Equal(new[] { "Border", "Button" }, root.Elements().Select(e => e.Name.LocalName));
            var border = root.Element(ns + "Border")!;
            Assert.Equal("1,2,3,4", border.Attribute("Margin")?.Value);
            var amount = border.Element(ns + "TextBlock")!;
            Assert.Equal(123.5, double.Parse(amount.Attribute("Width")!.Value, CultureInfo.InvariantCulture));
            Assert.Null(amount.Attribute("Text"));
            Assert.Empty(root.Descendants(ns + "ContentPresenter"));
            var rows = result.GetProperty("nodes").EnumerateArray().ToArray();
            Assert.Equal(new[] { "StackPanel", "MeterBorder", "TextBlock", "Button" },
                rows.Select(n => n.GetProperty("type").GetString()));
            Assert.Contains("CustomType", rows[1].GetProperty("omissions").GetRawText());
            Assert.Contains("Text:Binding", rows[2].GetProperty("omissions").GetRawText());
            Assert.Contains("Protected", rows[0].GetProperty("omissions").GetRawText());
            Assert.Equal(before, (meter.GetterReads, model.Reads));
            var whole = await client.Tool("serialize_to_xaml", new { targetId });
            Assert.Equal(ns + "Window", XElement.Parse(whole.GetProperty("xaml").GetString()!).Name);
            Assert.DoesNotContain("Private", whole.GetRawText());
            Assert.Equal(before, (meter.GetterReads, model.Reads));
        });
    }

    [WpfFact]
    public async Task XamlOmitsDynamicResourcesAndNeverReconstructsTheAppliedTemplateAsContent()
    {
        var host = new ContentControl
        {
            Name = "Order", Content = new TextBlock { Name = "Actual", Text = "PrivateText" },
            Template = (ControlTemplate)XamlReader.Parse("""
              <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ContentControl">
                <Grid x:Name="Generated"><ContentPresenter /></Grid>
              </ControlTemplate>
              """)
        };
        host.Resources.Add("PrivateKey", 91d);
        host.SetResourceReference(FrameworkElement.WidthProperty, "PrivateKey");
        var panel = new StackPanel { Children = { host } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var result = await client.Tool("serialize_to_xaml", new { targetId, elementId });
            Assert.DoesNotContain("Private", result.GetRawText());
            var fragment = XElement.Parse(result.GetProperty("xaml").GetString()!);
            Assert.Equal(new[] { "StackPanel", "ContentControl", "TextBlock" },
                fragment.DescendantsAndSelf().Select(e => e.Name.LocalName));
            Assert.Null(fragment.Elements().Single().Attribute("Width"));
            Assert.Contains("Width:Expression", result.GetRawText());
            panel.Children.Clear();
            for (int i = 0; i < 128; i++) panel.Children.Add(new Border());
            var limit = await client.Tool("serialize_to_xaml", new { targetId, elementId }, false);
            Assert.Equal("XamlLimit", limit.GetProperty("code").GetString());
            Assert.False(limit.TryGetProperty("xaml", out _));
        });
    }

    [WpfFact]
    public async Task XamlReconstructsStaticGridTracksAndAttachedLayoutWithoutDynamicSizes()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32.5) });
        var runtime = new ColumnDefinition();
        runtime.SetBinding(ColumnDefinition.WidthProperty, new Binding { Source = new GridLength(73) });
        grid.ColumnDefinitions.Add(runtime);
        var button = new Button { Name = "Submit" };
        Grid.SetRow(button, 1);
        Grid.SetColumnSpan(button, 2);
        grid.Children.Add(button);
        await WithPropertyTarget(new StackPanel { Children = { grid } }, async (client, targetId, elementId) =>
        {
            var result = await client.Tool("serialize_to_xaml", new { targetId, elementId });
            XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            var root = XElement.Parse(result.GetProperty("xaml").GetString()!).Element(ns + "Grid")!;
            var rows = root.Element(ns + "Grid.RowDefinitions")!.Elements(ns + "RowDefinition");
            Assert.Equal(new[] { "Auto", "2*" }, rows.Select(r => r.Attribute("Height")?.Value));
            var columns = root.Element(ns + "Grid.ColumnDefinitions")!.Elements(ns + "ColumnDefinition");
            Assert.Equal(new string?[] { "32.5", null }, columns.Select(c => c.Attribute("Width")?.Value));
            Assert.Contains("Column[1]:Binding", result.GetRawText());
            Assert.Equal("1", root.Element(ns + "Button")!.Attribute("Grid.Row")?.Value);
            Assert.Equal("2", root.Element(ns + "Button")!.Attribute("Grid.ColumnSpan")?.Value);
        });
    }

    [WpfFact]
    public async Task XamlDoesNotFlattenAHeaderIntoTheSingleContentSlotOrInvokeCustomAccessors()
    {
        var box = new GroupBox
        {
            Name = "Details", Header = new TextBlock { Name = "Title", Text = "PrivateHeader" },
            Content = new Border { Name = "Body", Width = 55 }
        };
        var custom = new CustomLogicalHost { Name = "Custom", Content = new Border { Name = "PrivateInner" } };
        var panel = new StackPanel { Children = { box, custom } };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            int before = custom.Reads;
            var result = await client.Tool("serialize_to_xaml", new { targetId, elementId });
            var xml = result.GetProperty("xaml").GetString()!;
            var group = XElement.Parse(xml).Elements().First();
            var content = Assert.Single(group.Elements());
            Assert.Equal("Body", content.Attribute("Name")?.Value);
            Assert.Contains("Header", result.GetProperty("nodes")[1].GetProperty("omissions").GetRawText());
            Assert.DoesNotContain("Private", result.GetRawText());
            Assert.Equal(before, custom.Reads);
            using var input = new System.IO.StringReader(xml);
            using var reader = new System.Xaml.XamlXmlReader(input);
            int objects = 0;
            while (reader.Read())
            {
                if (reader.NodeType != System.Xaml.XamlNodeType.StartObject) continue;
                Assert.False(reader.Type.IsUnknown);
                objects++;
            }
            Assert.True(objects >= 4);
        });
    }
}
