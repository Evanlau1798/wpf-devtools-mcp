using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal static DependencyProperty? LayoutProperty(FrameworkElement element, string? key) =>
        key switch
        {
            "FrameworkElement.Margin" => FrameworkElement.MarginProperty,
            "Control.Padding" when element is Control => Control.PaddingProperty,
            "Control.BorderThickness" when element is Control => Control.BorderThicknessProperty,
            "Border.Padding" when element is Border => Border.PaddingProperty,
            "Border.BorderThickness" when element is Border => Border.BorderThicknessProperty,
            "Grid.Padding" when element is Grid => Grid.PaddingProperty,
            "Grid.BorderThickness" when element is Grid => Grid.BorderThicknessProperty,
            "StackPanel.Padding" when element is StackPanel => StackPanel.PaddingProperty,
            "StackPanel.BorderThickness" when element is StackPanel => StackPanel.BorderThicknessProperty,
            "FrameworkElement.Width" => FrameworkElement.WidthProperty,
            "FrameworkElement.Height" => FrameworkElement.HeightProperty,
            "FrameworkElement.ActualWidth" => FrameworkElement.ActualWidthProperty,
            "FrameworkElement.ActualHeight" => FrameworkElement.ActualHeightProperty,
            "FrameworkElement.MinWidth" => FrameworkElement.MinWidthProperty,
            "FrameworkElement.MinHeight" => FrameworkElement.MinHeightProperty,
            "FrameworkElement.MaxWidth" => FrameworkElement.MaxWidthProperty,
            "FrameworkElement.MaxHeight" => FrameworkElement.MaxHeightProperty,
            "FrameworkElement.HorizontalAlignment" => FrameworkElement.HorizontalAlignmentProperty,
            "FrameworkElement.VerticalAlignment" => FrameworkElement.VerticalAlignmentProperty,
            "Control.IsEnabled" when element is Control => Control.IsEnabledProperty,
            "UIElement.IsHitTestVisible" => UIElement.IsHitTestVisibleProperty,
            "UIElement.Opacity" => UIElement.OpacityProperty,
            "UIElement.Visibility" => UIElement.VisibilityProperty,
            "Grid.Row" => Grid.RowProperty,
            "Grid.Column" => Grid.ColumnProperty,
            "Grid.RowSpan" => Grid.RowSpanProperty,
            "Grid.ColumnSpan" => Grid.ColumnSpanProperty,
            "StackPanel.Orientation" when element is StackPanel => StackPanel.OrientationProperty,
            _ => null
        };

    private static JsonElement Scalar(object? value) => value switch
    {
        Thickness t when double.IsFinite(t.Left) && double.IsFinite(t.Top) &&
            double.IsFinite(t.Right) && double.IsFinite(t.Bottom) =>
            JsonSerializer.SerializeToElement(new[] { t.Left, t.Top, t.Right, t.Bottom }),
        bool flag => JsonSerializer.SerializeToElement(flag),
        int i => JsonSerializer.SerializeToElement(i),
        double d when double.IsFinite(d) => JsonSerializer.SerializeToElement(d),
        double d => JsonSerializer.SerializeToElement(double.IsNaN(d) ? "NaN" :
            d > 0 ? "PositiveInfinity" : "NegativeInfinity"),
        Visibility or HorizontalAlignment or VerticalAlignment or Orientation =>
            JsonSerializer.SerializeToElement(((Enum)value).ToString()),
        _ => default
    };

    internal WinUiMessage PropertyDetails(WinUiMessage request, Func<bool> connected)
    {
        var reply = request with { PropertyName = null };
        var stale = reply with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        var element = active.Field;
        var target = element.GetType();
        // Only query Microsoft's projected types and known built-in identifiers.
        // No application property, metadata factory or CLR accessor is invoked.
        if (target.Assembly != typeof(FrameworkElement).Assembly || !WinUiMessage.ValidName(target.Name))
            return reply with { Error = "UnsupportedProperty" };
        var key = WinUiDefinition.Canonical(request.PropertyName);
        var property = LayoutProperty(element, key);
        if (property == null) return reply with { Error = "UnsupportedProperty" };

        var unavailable = reply with { Error = request.Method == "metadata" ? "MetadataUnavailable" : "ValueUnavailable" };
        try
        {
            if (request.Method == "layoutValue")
            {
                if (!WinUiDefinition.Writable(key, booleanProperties: true, thicknessProperties: true)) return reply with { Error = "UnsupportedProperty" };
                // Existing expression, local slot and animation base are distinct observations.
                // A local number cannot identify a literal, theme reference or compiled binding.
                bool local = !ReferenceEquals(element.ReadLocalValue(property), DependencyProperty.UnsetValue);
                bool expression = element.GetBindingExpression(property) != null;
                var reading = new WinUiLayoutValue(target.Name, key!, Scalar(element.GetValue(property)),
                    Scalar(element.GetAnimationBaseValue(property)), local ? "Present" : "Unset",
                    expression ? "Observed" : "Unknown");
                if (!connected() || !active.Current()) return stale;
                return reading.Valid(request.PropertyName) ? reply with { LayoutValue = reading } : unavailable;
            }
            var report = new WinUiDefinition(target.Name, key!, Scalar(property.GetMetadata(target)?.DefaultValue));
            if (!connected() || !active.Current()) return stale;
            return report.Valid(request.PropertyName) ? reply with { Definition = report } : unavailable;
        }
        catch (Exception e) when (e is not (AccessViolationException or OutOfMemoryException))
        {
            return unavailable;
        }
    }
}
