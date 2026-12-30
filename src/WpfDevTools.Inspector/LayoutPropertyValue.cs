#if !NET8_0
using System.Text.Json;
using System.Windows;

namespace WpfDevTools.Inspector;

// Project exact, already-acquired WPF structs into fixed JSON fields.
internal static class LayoutPropertyValue
{
    internal static bool Supports(Type type) =>
        type == typeof(CornerRadius) || type == typeof(GridLength) || type == typeof(Point) ||
        type == typeof(Size) || type == typeof(Rect) || type == typeof(Vector) || type == typeof(Thickness);

    internal static (string, JsonElement?) Present(Type type, object? value)
    {
        if (value == null) return ("Null", null);
        if (value.GetType() != type) return ("Withheld", null);

        bool nonFinite = false;
        object? fields = value switch
        {
            CornerRadius corners => new
            {
                topLeft = Number(corners.TopLeft), topRight = Number(corners.TopRight),
                bottomRight = Number(corners.BottomRight), bottomLeft = Number(corners.BottomLeft)
            },
            GridLength { GridUnitType: GridUnitType.Auto } length => new { unit = "Auto", value = Number(length.Value) },
            GridLength { GridUnitType: GridUnitType.Pixel } length => new { unit = "Pixel", value = Number(length.Value) },
            GridLength { GridUnitType: GridUnitType.Star } length => new { unit = "Star", value = Number(length.Value) },
            Point point => new { x = Number(point.X), y = Number(point.Y) },
            Vector vector => new { x = Number(vector.X), y = Number(vector.Y) },
            Size { IsEmpty: true } or Rect { IsEmpty: true } => new { isEmpty = true },
            Size size => new { width = Number(size.Width), height = Number(size.Height) },
            Rect rect => new
            {
                x = Number(rect.X), y = Number(rect.Y), width = Number(rect.Width), height = Number(rect.Height)
            },
            Thickness edges => new
            {
                left = Number(edges.Left), top = Number(edges.Top), right = Number(edges.Right), bottom = Number(edges.Bottom)
            },
            _ => null
        };

        return fields == null ? ("Withheld", null) :
            (nonFinite ? "NonFinite" : "Value", JsonSerializer.SerializeToElement(fields));

        object Number(double component)
        {
            if (double.IsFinite(component)) return component;
            nonFinite = true;
            return double.IsNaN(component) ? "NaN" : component > 0 ? "PositiveInfinity" : "NegativeInfinity";
        }
    }
}
#endif
