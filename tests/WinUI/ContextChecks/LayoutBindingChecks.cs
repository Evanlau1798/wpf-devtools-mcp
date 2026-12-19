using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

internal static class LayoutBindingChecks
{
    private sealed class Counter : IValueConverter
    {
        internal int Count;
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            Count++;
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new InvalidOperationException("A read should never update the source.");
    }

    internal static async Task Verify(Client client, StackPanel parent, Border literal, Border compiled)
    {
        var dynamicTarget = new Border { Name = "BoundLayout" };
        var counter = new Counter();
        void Bind(DependencyProperty property, string path) =>
            dynamicTarget.SetBinding(property, new Binding
            {
                Source = literal, Path = new PropertyPath(path), Mode = BindingMode.OneWay, Converter = counter
            });
        Bind(FrameworkElement.WidthProperty, "Width");
        Bind(UIElement.VisibilityProperty, "Visibility");
        Bind(Grid.RowProperty, "Tag");
        literal.Tag = 2;
        parent.Children.Add(dynamicTarget);
        try
        {
            await Task.Delay(100);
            if (compiled.Width != literal.Width || dynamicTarget.Width != compiled.Width || compiled.Width != 41.5 ||
                dynamicTarget.Visibility != Visibility.Visible || Grid.GetRow(dynamicTarget) != 2 ||
                dynamicTarget.GetBindingExpression(FrameworkElement.WidthProperty) == null ||
                compiled.GetBindingExpression(FrameworkElement.WidthProperty) != null || counter.Count < 3)
                throw new InvalidOperationException("No same-value ordinary binding, compiled binding and literal controls.");
            int before = counter.Count;
            await ValueChecks.Verify(client, parent, literal, compiled, dynamicTarget);
            if (counter.Count != before) throw new InvalidOperationException("Reading layout values evaluated a converter.");
            var id = await client.Select("sdkName", dynamicTarget.Name);
            async Task<JsonElement> Inspect(string key)
            {
                var result = await client.Inspect("get_bindings", id, key);
                if (result.GetProperty("source").GetString() != "sdk" ||
                    result.GetProperty("elementId").GetString() != id ||
                    result.GetProperty("propertyName").GetString() != key ||
                    result.GetProperty("sourceEvaluated").GetBoolean() ||
                    result.GetProperty("transfer").GetString() != "Unknown" ||
                    result.TryGetProperty("toSourceId", out var offer) && offer.ValueKind != JsonValueKind.Null)
                    throw new InvalidOperationException("Wrong binding scope, side effect or update offer.");
                return result;
            }
            foreach (var (property, path) in new[] { ("Width", "Width"), ("FrameworkElement.Width", "Width"),
                ("Visibility", "Visibility"), ("Grid.Row", "Tag") })
            {
                var evidence = await Inspect(property);
                if (evidence.GetProperty("kind").GetString() != "Binding" || evidence.GetProperty("mode").GetString() != "OneWay" ||
                    evidence.GetProperty("sourceKind").GetString() != "Source" || !evidence.GetProperty("hasConverter").GetBoolean() ||
                    evidence.GetProperty("path").GetString() != path)
                    throw new InvalidOperationException("A real layout expression was not identified.");
            }
            foreach (var key in new[] { "Height", "MinWidth", "MaxWidth", "MinHeight", "MaxHeight", "Opacity",
                "HorizontalAlignment", "VerticalAlignment", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan" })
                if ((await Inspect(key)).GetProperty("kind").GetString() != "Unknown")
                    throw new InvalidOperationException($"Missing expression was misclassified: {key}.");
            foreach (var key in new[] { "ActualWidth", "Row", "Button.Width", "width", "Orientation" })
                await client.Inspect("get_bindings", id, key, "Unsupported");
            foreach (var item in new[] { literal, compiled })
            {
                string old = id;
                id = await client.Select("sdkName", item.Name);
                await client.Inspect("get_bindings", old, "Width", "StaleElement");
                if ((await Inspect("Width")).GetProperty("kind").GetString() != "Unknown")
                    throw new InvalidOperationException("Absence of an expression was mistaken for a literal.");
            }
            id = await client.Select("sdkName", parent.Name);
            if ((await Inspect("StackPanel.Orientation")).GetProperty("kind").GetString() != "Unknown" ||
                counter.Count != before)
                throw new InvalidOperationException("Inspection executed a converter or misread the panel.");
            literal.Width = 62.5;
            await Task.Delay(80);
            if (counter.Count != before + 1 || dynamicTarget.Width != 62.5 || compiled.Width != 41.5)
                throw new InvalidOperationException("Live update control did not separate the binding from x:Bind OneTime.");
            Console.WriteLine("WinUI bindings: three equal widths, existing expressions, 15 keys, no extra converter, changed source control.");
        }
        finally
        {
            parent.Children.Remove(dynamicTarget);
            literal.Width = 41.5;
        }
    }
}
