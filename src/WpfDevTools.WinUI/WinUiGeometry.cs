using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal static class WinUiGeometry
{
    // Called on the selected window's DispatcherQueue. This is a snapshot of XAML
    // layout and explicit Clip properties. It does not force layout or inspect pixels.
    internal static PublishedGeometry? Read(FrameworkElement element, FrameworkElement root, long generation)
    {
        if (element.XamlRoot is not { } surface) return null;
        var clips = new List<PublishedClip>();
        DependencyObject? node = element;
        for (int distance = 0; distance < 128; distance++)
        {
            if (node is not UIElement ui || ui.Projection != null || ui.Transform3D != null) return null;
            if (ui.Clip is { } clip)
            {
                if (clips.Count >= PublishedGeometry.MaxClips) return null;
                var kind = ui is ScrollContentPresenter ? "ScrollContentPresenter" : "Element";
                clips.Add(new(distance, kind, Corners(ui, clip.Rect, clip.Transform)));
            }
            if (ReferenceEquals(node, root)) break;
            node = VisualTreeHelper.GetParent(node);
        }
        if (!ReferenceEquals(node, root)) return null;
        LayoutPoint? parentOrigin = null;
        if (!ReferenceEquals(element, root) && VisualTreeHelper.GetParent(element) is UIElement parent)
        {
            var point = element.TransformToVisual(parent).TransformPoint(default);
            parentOrigin = new(point.X, point.Y);
        }
        var render = element.RenderSize;
        var result = new PublishedGeometry(generation, new(element.ActualWidth, element.ActualHeight),
            SizeOf(element.DesiredSize), SizeOf(render), surface.RasterizationScale, SizeOf(surface.Size),
            parentOrigin, Corners(element, new Rect(0, 0, render.Width, render.Height), null), clips.ToArray());
        return result.Valid(generation) ? result : null;
    }

    private static LayoutSize SizeOf(Size size) => new(size.Width, size.Height);

    private static LayoutPoint[] Corners(UIElement owner, Rect rect, Transform? local)
    {
        var toRoot = owner.TransformToVisual(null);
        LayoutPoint Map(double x, double y)
        {
            var input = new Point(x, y);
            var p = toRoot.TransformPoint(local?.TransformPoint(input) ?? input);
            return new(p.X, p.Y);
        }
        return [Map(rect.Left, rect.Top), Map(rect.Right, rect.Top),
            Map(rect.Right, rect.Bottom), Map(rect.Left, rect.Bottom)];
    }
}
