using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfDevTools.Inspector;
using Xunit;
using Xunit.Abstractions;

namespace WpfDevTools.Tests.Unit;

[Collection("MCP process")]
public sealed class WpfLayoutValueTests(ITestOutputHelper output)
{
    private class LayoutProbe : Border
    {
        internal static readonly DependencyProperty AnchorProperty = Register("Anchor", new Point(1, 2));
        internal static readonly DependencyProperty ExtentProperty = Register("Extent", Size.Empty);
        internal static readonly DependencyProperty BoundsProperty = Register("Bounds", Rect.Empty);
        internal static readonly DependencyProperty OffsetProperty = Register("Offset", new Vector(-2, 3));
        internal static readonly DependencyProperty InsetsProperty = Register("Insets", new Thickness(1, 2, 3, 4));
        internal static readonly DependencyProperty TrackProperty = Register("Track", GridLength.Auto);
        internal static readonly DependencyProperty OptionalAnchorProperty = DependencyProperty.Register(
            "OptionalAnchor", typeof(Point?), typeof(LayoutProbe), new PropertyMetadata(null));
        internal static readonly DependencyProperty ObjectSlotProperty = DependencyProperty.Register(
            "ObjectSlot", typeof(object), typeof(LayoutProbe), new PropertyMetadata(new Point(21, 22)));
        internal static readonly DependencyProperty ImpostorPointProperty = Register("ImpostorPoint", new Impostor.Point());

        private static DependencyProperty Register<T>(string name, T initial) where T : struct =>
            DependencyProperty.Register(name, typeof(T), typeof(LayoutProbe), new PropertyMetadata(initial));

        public Point Anchor => throw new InvalidOperationException("CLR wrapper was evaluated");
    }

    private sealed class DerivedLayoutProbe : LayoutProbe
    {
        static DerivedLayoutProbe() =>
            AnchorProperty.OverrideMetadata(typeof(DerivedLayoutProbe), new PropertyMetadata(new Point(5, 6)));
    }

    private sealed class AliasLayoutProbe : Border
    {
        internal static readonly DependencyProperty InsetsProperty = LayoutProbe.InsetsProperty.AddOwner(
            typeof(AliasLayoutProbe), new FrameworkPropertyMetadata(new Thickness(5, 6, 7, 8)));

        static AliasLayoutProbe() { }
    }

    private static class Impostor
    {
        internal struct Point
        {
            public double X => throw new InvalidOperationException("Impostor getter was evaluated");
            public double Y => throw new InvalidOperationException("Impostor getter was evaluated");
            public override string ToString() => throw new InvalidOperationException("Impostor was formatted");
        }
    }

    [WpfFact]
    public async Task RegisteredBorderCornerRadiusSeparatesDefaultFromActual()
    {
        var border = new Border { CornerRadius = new CornerRadius(1, 2, 3, 4) };
        var property = Resolve(border, "Border.CornerRadius");
        Assert.Same(Border.CornerRadiusProperty, property.Id);
        Assert.Same(typeof(CornerRadius), property.Id.PropertyType);
        Assert.Equal(new CornerRadius(), Border.CornerRadiusProperty.GetMetadata(typeof(Border)).DefaultValue);
        Assert.Equal(new CornerRadius(1, 2, 3, 4), StoredValue.Get(border, Border.CornerRadiusProperty));

        var description = property.Describe(border);
        var source = property.Observe(border);
        Value("Value", """{"topLeft":0,"topRight":0,"bottomRight":0,"bottomLeft":0}""",
            description.DefaultState, description.DefaultValue);
        Value("Value", """{"topLeft":1,"topRight":2,"bottomRight":3,"bottomLeft":4}""",
            source.ValueState, source.Value);
        Assert.Equal("Local", source.BaseSource);
        Assert.False(LocalValues.Supports(border, property.Id));

        using var stream = new System.IO.MemoryStream();
        await InspectionProtocol.WriteAsync(stream, new InspectionResponse(1, Guid.Empty, Property: new(Source: source)), default);
        stream.Position = 0;
        var response = await InspectionProtocol.ReadAsync<InspectionResponse>(stream, default);
        Value("Value", """{"topLeft":1,"topRight":2,"bottomRight":3,"bottomLeft":4}""",
            response.Property!.Source!.ValueState, response.Property.Source.Value);
    }

    [WpfFact]
    public void SelectedLayoutValueStaysScopedAndReadOnlyUntilSelectionIsStale()
    {
        var selected = new Border { Name = "Selected", CornerRadius = new CornerRadius(3) };
        var other = new Border { Name = "Other", CornerRadius = new CornerRadius(97), Tag = "UnrelatedProbe" };
        var panel = new StackPanel { Children = { selected, other } };
        var window = new Window { Content = panel, ShowActivated = false, ShowInTaskbar = false, Width = 220, Height = 140 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var inspection = new WindowInspection(window);
            var tree = inspection.VisualTree(null, new(Filter: "Border"), default);
            var id = Assert.Single(tree.Page!.Nodes, n => n.Name == selected.Name).ElementId;
            Assert.NotNull(id);
            var query = new PropertyQuery("Border.CornerRadius");
            var read = inspection.Diagnose("source", id, query, default);
            // The first query can load WPF's existing built-in edit catalog.
            if (read.Error == "PropertyRegistryChanged") read = inspection.Diagnose("source", id, query, default);
            Assert.Null(read.Error);
            var source = Assert.IsType<PropertySource>(read.Source);
            var metadata = Assert.IsType<PropertyDefinition>(inspection.Diagnose("metadata", id, query, default).Metadata);
            Assert.Equal(("Value", "Value"), (source.ValueState, metadata.DefaultState));
            Value("Value", """{"topLeft":3,"topRight":3,"bottomRight":3,"bottomLeft":3}""", source.ValueState, source.Value);
            Value("Value", """{"topLeft":0,"topRight":0,"bottomRight":0,"bottomLeft":0}""", metadata.DefaultState, metadata.DefaultValue);
            Assert.Null(source.ChangeId);
            Assert.Null(source.StyleAction);
            Assert.Equal(new CornerRadius(3), selected.CornerRadius);
            Assert.Equal(new CornerRadius(97), other.CornerRadius);

            panel.Children.Remove(selected);
            Assert.Equal(new PropertyResult("StaleElement"), inspection.Diagnose("source", id, query, default));
            Assert.Equal(new PropertyResult("StaleElement"), inspection.Diagnose("metadata", id, query, default));
        }
        finally
        {
            window.Close();
        }
    }

    [WpfFact]
    public void DerivedAndAliasMetadataRemainDistinctFromOwnStoredValue()
    {
        var plain = new LayoutProbe();
        var derived = new DerivedLayoutProbe();
        var alias = new AliasLayoutProbe();
        derived.SetValue(LayoutProbe.AnchorProperty, new Point(9, -4));
        alias.SetValue(AliasLayoutProbe.InsetsProperty, new Thickness(0, -1, 12, 4));

        Check(plain, "Anchor", typeof(Point), """{"x":1,"y":2}""", """{"x":1,"y":2}""", "Default");
        var result = Check(derived, "Anchor", typeof(Point), """{"x":5,"y":6}""", """{"x":9,"y":-4}""", "Local");
        Assert.Equal(nameof(DerivedLayoutProbe), result.TargetType);
        result = Check(alias, "AliasLayoutProbe.Insets", typeof(Thickness),
            """{"left":5,"top":6,"right":7,"bottom":8}""", """{"left":0,"top":-1,"right":12,"bottom":4}""", "Local");
        Assert.Equal(nameof(AliasLayoutProbe), result.Owner);
        Assert.Equal(nameof(LayoutProbe), result.RegisteredOwner);
    }

    [WpfFact]
    public void NativeGridLengthsAndFourEdgeCompatibility()
    {
        var column = new ColumnDefinition { Width = new GridLength(2.5, GridUnitType.Star) };
        Check(column, "ColumnDefinition.Width", typeof(GridLength),
            """{"unit":"Star","value":1}""", """{"unit":"Star","value":2.5}""", "Local");
        column.Width = new GridLength(24);
        Check(column, "ColumnDefinition.Width", typeof(GridLength),
            """{"unit":"Star","value":1}""", """{"unit":"Pixel","value":24}""", "Local");
        column.Width = new GridLength(14, GridUnitType.Auto);
        Check(column, "ColumnDefinition.Width", typeof(GridLength),
            """{"unit":"Star","value":1}""", """{"unit":"Auto","value":1}""", "Local");

        var border = new Border { Margin = new Thickness(-1, 2, 3, 4), Padding = new Thickness(3, 4, 5, 6) };
        Check(border, "FrameworkElement.Margin", typeof(Thickness), "[0,0,0,0]", "[-1,2,3,4]", "Local");
        Check(border, "Border.Padding", typeof(Thickness), "[0,0,0,0]", "[3,4,5,6]", "Local");
        Assert.True(LocalValues.Supports(border, FrameworkElement.MarginProperty));
        Assert.True(LocalValues.Supports(border, Border.PaddingProperty));
        Assert.True(PropertyCatalog.ValidRead("source", "Margin", new(Source: Resolve(border, "Margin").Observe(border))));
    }

    [WpfFact]
    public void EmptyNullableAndNonFiniteLayoutValuesKeepTheirMeaning()
    {
        var node = new LayoutProbe();
        node.SetValue(LayoutProbe.ExtentProperty, new Size(0, 0));
        node.SetValue(LayoutProbe.BoundsProperty, new Rect(-2, 3, 0, 0));
        node.SetValue(LayoutProbe.OffsetProperty, new Vector(double.PositiveInfinity, double.NegativeInfinity));
        node.SetValue(LayoutProbe.AnchorProperty, new Point(double.NaN, 7));
        node.SetValue(LayoutProbe.InsetsProperty, new Thickness(-1, double.NaN, double.PositiveInfinity, 0));

        Check(node, "Extent", typeof(Size), """{"isEmpty":true}""", """{"width":0,"height":0}""", "Local");
        Check(node, "Bounds", typeof(Rect), """{"isEmpty":true}""", """{"x":-2,"y":3,"width":0,"height":0}""", "Local");
        Check(node, "Offset", typeof(Vector), """{"x":-2,"y":3}""",
            """{"x":"PositiveInfinity","y":"NegativeInfinity"}""", "Local", "NonFinite");
        Check(node, "Anchor", typeof(Point), """{"x":1,"y":2}""", """{"x":"NaN","y":7}""", "Local", "NonFinite");
        Check(node, "Insets", typeof(Thickness), """{"left":1,"top":2,"right":3,"bottom":4}""",
            """{"left":-1,"top":"NaN","right":"PositiveInfinity","bottom":0}""", "Local", "NonFinite");

        var optional = Resolve(node, "OptionalAnchor");
        Assert.Equal("Null", optional.Describe(node).DefaultState);
        Assert.Equal("Null", optional.Observe(node).ValueState);
        node.SetValue(LayoutProbe.OptionalAnchorProperty, new Point(4, 5));
        var source = optional.Observe(node);
        Value("Value", """{"x":4,"y":5}""", source.ValueState, source.Value);
        Assert.Equal("Point?", optional.Describe(node).PropertyType);
    }

    private sealed class AnchorSource
    {
        public int Reads { get; private set; }

        public Point Current
        {
            get
            {
                Reads++;
                return new(51, 52);
            }
        }
    }

    [WpfFact]
    public void ProjectingAStoredBindingDoesNotEvaluateItsSource()
    {
        var node = new LayoutProbe();
        var model = new AnchorSource();
        BindingOperations.SetBinding(node, LayoutProbe.AnchorProperty,
            new Binding(nameof(AnchorSource.Current)) { Source = model, Mode = BindingMode.OneWay });
        int originalReads = model.Reads;
        Assert.True(originalReads > 0);

        var anchor = Resolve(node, "Anchor");
        var source = anchor.Observe(node);
        Assert.True(source.IsExpression);
        Assert.Equal("Local", source.BaseSource);
        Value("Value", """{"x":51,"y":52}""", source.ValueState, source.Value);
        var metadata = anchor.Describe(node);
        Value("Value", """{"x":1,"y":2}""", metadata.DefaultState, metadata.DefaultValue);
        Assert.Equal(originalReads, model.Reads);
    }

    [WpfFact]
    public void ObjectSlotsNamesakesAndDeferredLayoutValuesAreWithheld()
    {
        var node = new LayoutProbe { Tag = new Point(7, 8) };
        node.SetValue(LayoutProbe.ObjectSlotProperty, new Point(9, 10));
        foreach (string name in new[] { "ObjectSlot", "ImpostorPoint", "Tag" })
        {
            var property = Resolve(node, name);
            Assert.Equal("Withheld", property.Observe(node).ValueState);
            Assert.Null(property.Observe(node).Value);
        }
        Assert.Equal("Withheld", Resolve(node, "ObjectSlot").Describe(node).DefaultState);
        Assert.Equal("Withheld", Resolve(node, "ImpostorPoint").Describe(node).DefaultState);

        var values = new ResourceDictionary { ["Pending"] = new Point(11, 12) };
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
        var type = typeof(Application).Assembly.GetType("System.Windows.DeferredResourceReference", true)!;
        var reference = Activator.CreateInstance(type, flags, null, [values, "Pending"], null)!;
        typeof(DependencyObject).GetMethod("SetDeferredValue", flags)!.Invoke(node, [LayoutProbe.AnchorProperty, reference]);
        bool Realized() => (bool)type.GetProperty("IsInflated", flags)!.GetValue(reference)!;
        Assert.False(Realized());
        Assert.Same(reference, StoredValue.Get(node, LayoutProbe.AnchorProperty));
        var anchor = Resolve(node, "Anchor");
        var pending = anchor.Observe(node);
        Assert.Equal("Local", pending.BaseSource);
        Assert.Equal("Withheld", pending.ValueState);
        Assert.Null(pending.Value);
        Assert.False(Realized());
        Assert.Equal(new Point(11, 12), node.GetValue(LayoutProbe.AnchorProperty));
        Assert.True(Realized());
    }

    private PropertyDefinition Check(DependencyObject node, string name, Type type, string expectedDefault,
        string expectedValue, string baseSource, string expectedState = "Value")
    {
        var property = Resolve(node, name);
        Assert.Same(type, property.Id.PropertyType);
        var description = property.Describe(node);
        Value("Value", expectedDefault, description.DefaultState, description.DefaultValue);
        var source = property.Observe(node);
        Assert.Equal(baseSource, source.BaseSource);
        Value(expectedState, expectedValue, source.ValueState, source.Value);
        return description;
    }

    private static WpfProperty Resolve(DependencyObject node, string name)
    {
        Assert.True(node.Dispatcher.CheckAccess());
        Assert.Null(PropertyIndex.Open(name, default, out var index));
        Assert.Equal("wpf-registered", index.Coverage);
        Assert.Null(index.Resolve(node, out var property));
        return Assert.IsType<WpfProperty>(property);
    }

    private void Value(string expectedState, string expected, string state, JsonElement? actual)
    {
        Assert.Equal(expectedState, state);
        Assert.NotNull(actual);
        output.WriteLine($"{state} {actual.Value.GetRawText()}");
        using var json = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(json.RootElement, actual.Value), $"Expected {expected}, got {actual.Value.GetRawText()}");
    }
}
