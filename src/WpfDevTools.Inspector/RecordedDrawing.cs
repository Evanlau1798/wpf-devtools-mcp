using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfDevTools.Inspector;

// Read the retained drawing's dependencies without replaying RenderData into
// a DrawingGroup. Replay may connect the reconstructed objects to animation clocks.
// Never enumerate a resource dictionary or evaluate unused brush properties.
internal static class RecordedDrawing
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Assembly Core = typeof(Visual).Assembly;
    private static readonly Type? Data = Core.GetType("System.Windows.Media.RenderData");
    private static readonly FieldInfo? UiContent = typeof(UIElement).GetField("_drawingContent", Hidden);
    private static readonly FieldInfo? VisualContent = typeof(DrawingVisual).GetField("_content", Hidden);
    private static readonly FieldInfo? Dependencies = Data?.GetField("_dependentResources", Hidden);
    private static readonly PropertyInfo? Count = Dependencies?.FieldType.GetProperty("Count");
    private static readonly PropertyInfo? Item = Dependencies?.FieldType.GetProperty("Item", [typeof(int)]);
    private static readonly FieldInfo? Indices = typeof(GlyphRun).GetField("_glyphIndices", Hidden);
    private static readonly FieldInfo? Advances = typeof(GlyphRun).GetField("_advanceWidths", Hidden);
    private static readonly FieldInfo? Offsets = typeof(GlyphRun).GetField("_glyphOffsets", Hidden);
    private static readonly Type? Distances = Core.GetType("MS.Internal.TextFormatting.ThousandthOfEmRealDoubles");
    private static readonly Type? Points = Core.GetType("MS.Internal.TextFormatting.ThousandthOfEmRealPoints");

    internal static bool Supported { get; } = VerifiedLayout();

    private static bool VerifiedLayout()
    {
        var storage = typeof(DependencyObject).Assembly;
        var content = Core.GetType("System.Windows.Media.IDrawingContent");
        return Core.GetName().Version?.Major == 10 && storage.GetName().Version?.Major == 10 &&
            Data != null && content != null && content.IsAssignableFrom(Data) &&
            UiContent?.FieldType == content && VisualContent?.FieldType == content &&
            Dependencies?.FieldType is { IsGenericType: true } list &&
            list.GetGenericTypeDefinition() == storage.GetType("MS.Utility.FrugalStructList`1") &&
            list.GetGenericArguments() is [var arg] && arg == typeof(object) &&
            Count?.PropertyType == typeof(int) && Item?.PropertyType == typeof(object) &&
            Indices?.FieldType == typeof(IList<ushort>) && Advances?.FieldType == typeof(IList<double>) &&
            Offsets?.FieldType == typeof(IList<Point>);
    }

    internal static bool CanRender(Visual visual, ref int remaining, CancellationToken token)
    {
        if (!Supported) return false;
        object? data;
        if (visual is UIElement) data = UiContent!.GetValue(visual);
        else if (visual is DrawingVisual) data = VisualContent!.GetValue(visual);
        else return visual.GetType() == typeof(ContainerVisual);
        if (data == null) return true;
        if (data.GetType() != Data || Dependencies!.GetValue(data) is not { } bag ||
            Count!.GetValue(bag) is not int n || n < 0 || n > remaining) return false;
        remaining -= n;
        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            if (!Known(Item!.GetValue(bag, [i]))) return false;
        }
        return true;
    }

    private static bool Known(object? resource)
    {
        // GlyphRun accepts user-supplied lists. Creating a second render channel
        // indexes them, so check the concrete backing storage without enumerating.
        if (resource is GlyphRun run)
        {
            var dx = Advances!.GetValue(run);
            var offset = Offsets!.GetValue(run);
            return Indices!.GetValue(run) is ushort[] &&
                (dx is double[] || dx != null && dx.GetType() == Distances) &&
                (offset is null or Point[] || offset.GetType() == Points);
        }
        if (resource is not Freezable { IsFrozen: true }) return false;
        return resource switch
        {
            SolidColorBrush or LinearGradientBrush or RadialGradientBrush => true,
            Pen pen => pen.Brush == null || Known(pen.Brush),
            RectangleGeometry or EllipseGeometry or StreamGeometry or PathGeometry or GuidelineSet => true,
            CachedBitmap bitmap => bitmap.PixelWidth * (long)bitmap.PixelHeight <= ElementImage.MaxPixels,
            _ => false
        };
    }
}
