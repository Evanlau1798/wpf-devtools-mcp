using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ContextChecks;

internal static class MetadataChecks
{
    private sealed class Meter : ContentControl
    {
        internal static int Reads;
        public new static DependencyProperty WidthProperty { get { Reads++; return FrameworkElement.WidthProperty; } }
        public new double Width { get { Reads++; return base.Width; } set => base.Width = value; }
        public override string ToString() { Reads++; return "unpublished"; }
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var root = new Grid { Name = "PropertyRoot" };
        var child = new Border { Name = "MetadataItem", Width = 41.5, Height = 22, Opacity = 0.6 };
        Grid.SetRow(child, 2);
        root.Children.Add(child);
        var custom = new Meter { Name = "CustomMeter", Width = 17 };
        root.Children.Add(custom);
        parent.Children.Insert(0, root);
        try
        {
            await Task.Delay(130);
            var type = child.GetType();
            var width = FrameworkElement.WidthProperty.GetMetadata(type).DefaultValue;
            var row = Grid.RowProperty.GetMetadata(type).DefaultValue;
            var opacity = UIElement.OpacityProperty.GetMetadata(type).DefaultValue;
            var visibility = UIElement.VisibilityProperty.GetMetadata(type).DefaultValue;
            var actual = FrameworkElement.ActualWidthProperty.GetMetadata(type).DefaultValue;
            Console.WriteLine($"WinUI GetMetadata: Width={width}, Grid.Row={row}, Opacity={opacity}, " +
                $"Visibility={visibility}, ActualWidth={actual}; actual Width={child.Width}, Grid.Row={Grid.GetRow(child)}.");
            if (width is not double d || !double.IsNaN(d) || row is not 0 || opacity is not 1d ||
                visibility is not Visibility.Visible || actual is not 0d || child.Width != 41.5 || Grid.GetRow(child) != 2)
                throw new InvalidOperationException("Could not distinguish registered defaults from effective values.");
            int reads = Meter.Reads;
            var id = await client.Select("sdkName", child.Name);
            async Task<JsonElement> Metadata(string key)
            {
                var result = await client.Inspect("get_dp_metadata", id, key);
                if (result.GetProperty("source").GetString() != "sdk" ||
                    result.GetProperty("elementId").GetString() != id || result.GetRawText().Contains("unpublished"))
                    throw new InvalidOperationException("Wrong source, wrong identity or application data.");
                return result.GetProperty("metadata");
            }
            var proof = await Metadata("FrameworkElement.Width");
            if (proof.GetProperty("targetType").GetString() != type.Name ||
                proof.GetProperty("owner").GetString() != nameof(FrameworkElement) ||
                proof.GetProperty("propertyName").GetString() != "Width" ||
                proof.GetProperty("propertyType").GetString() != "Double" ||
                proof.GetProperty("defaultState").GetString() != "NonFinite" ||
                proof.GetProperty("defaultValue").GetString() != "NaN" ||
                proof.GetProperty("affectsMeasure").ValueKind != JsonValueKind.Null ||
                proof.GetProperty("inherits").ValueKind != JsonValueKind.Null)
                throw new InvalidOperationException("The SDK confused a default, current value or unavailable WPF flag.");
            var gridRow = await Metadata("Grid.Row");
            if (!gridRow.GetProperty("attached").GetBoolean() || gridRow.GetProperty("defaultValue").GetInt32() != 0 ||
                !(await Metadata("ActualWidth")).GetProperty("readOnly").GetBoolean() ||
                (await Metadata("Visibility")).GetProperty("defaultValue").GetString() != "Visible" ||
                (await Metadata("Opacity")).GetProperty("defaultValue").GetDouble() != 1)
                throw new InvalidOperationException("Metadata differs from the actual framework query.");
            child.Width = 83;
            if ((await Metadata("Width")).GetProperty("defaultValue").GetString() != "NaN")
                throw new InvalidOperationException("A local change altered the reported default.");
            foreach (var key in new[] { "Row", "Button.Width", "GetType", "Password", "width", "StackPanel.Orientation" })
                await client.Inspect("get_dp_metadata", id, key, "UnsupportedProperty");
            // Independent app-side ground truth for the rest of the supported surface.
            foreach (var (name, registered) in new (string, DependencyProperty)[]
            {
                ("Height", FrameworkElement.HeightProperty), ("ActualHeight", FrameworkElement.ActualHeightProperty),
                ("MinWidth", FrameworkElement.MinWidthProperty), ("MinHeight", FrameworkElement.MinHeightProperty),
                ("MaxWidth", FrameworkElement.MaxWidthProperty), ("MaxHeight", FrameworkElement.MaxHeightProperty),
                ("HorizontalAlignment", FrameworkElement.HorizontalAlignmentProperty),
                ("VerticalAlignment", FrameworkElement.VerticalAlignmentProperty),
                ("Grid.Column", Grid.ColumnProperty), ("Grid.RowSpan", Grid.RowSpanProperty),
                ("Grid.ColumnSpan", Grid.ColumnSpanProperty)
            })
            {
                var expected = registered.GetMetadata(type).DefaultValue;
                var observed = (await Metadata(name)).GetProperty("defaultValue");
                bool matched = expected switch
                {
                    int number => observed.GetInt32() == number,
                    double number when double.IsPositiveInfinity(number) => observed.GetString() == "PositiveInfinity",
                    double number when double.IsNegativeInfinity(number) => observed.GetString() == "NegativeInfinity",
                    double number when double.IsNaN(number) => observed.GetString() == "NaN",
                    double number => observed.GetDouble() == number,
                    HorizontalAlignment h => observed.GetString() == h.ToString(),
                    VerticalAlignment v => observed.GetString() == v.ToString(),
                    _ => false
                };
                if (!matched) throw new InvalidOperationException($"Incorrect metadata for {name}.");
            }
            var stack = new StackPanel { Name = "OrientationSample", Orientation = Orientation.Horizontal };
            root.Children.Add(stack);
            await Task.Delay(120);
            id = await client.Select("sdkName", stack.Name);
            if ((await Metadata("StackPanel.Orientation")).GetProperty("defaultValue").GetString() != "Vertical" ||
                stack.Orientation != Orientation.Horizontal)
                throw new InvalidOperationException("Orientation default or applicability was wrong.");
            var previous = id;
            id = await client.Select("sdkName", custom.Name);
            await client.Inspect("get_dp_metadata", previous, "Width", "StaleElement");
            await client.Inspect("get_dp_metadata", id, "Width", "UnsupportedProperty");
            await client.Inspect("get_dp_value_source", id, "Width", "UnsupportedProperty");
            if (Meter.Reads != reads) throw new InvalidOperationException("A custom getter was evaluated.");
            Console.WriteLine("WinUI metadata: 17 defaults, read-only and attached properties, no custom getters, rejection and stale identity verified.");
        }
        finally { parent.Children.Remove(root); }
    }
}
