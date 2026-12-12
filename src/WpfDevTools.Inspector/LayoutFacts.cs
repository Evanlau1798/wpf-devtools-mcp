using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record LayoutSize(double Width, double Height);
internal sealed record LayoutPoint(double X, double Y);
internal sealed record LayoutBox(double X, double Y, double Width, double Height);
internal sealed record LayoutMatrix(double M11, double M12, double M21, double M22, double OffsetX, double OffsetY);
internal sealed record LayoutFacts(bool IsMeasureValid, bool IsArrangeValid, bool PathValid, bool IsVisible,
    double DpiScaleX, double DpiScaleY, int? CollapsedDistance, LayoutSize? Actual = null, LayoutSize? Desired = null,
    LayoutSize? Render = null, LayoutMatrix? ToWindow = null, LayoutBox? WindowBounds = null,
    LayoutPoint? ScreenOriginPixels = null);
internal sealed record ClipLayer(int Distance, string Type, string Shape, LayoutBox? Bounds);
internal sealed record ClippingFacts(bool IsVisible, LayoutBox ClientBounds, List<ClipLayer> Clips,
    LayoutBox? IntersectionBounds, double Area);

public sealed partial class WindowInspection
{
    private const double ClipTolerance = 0.05;

    private PropertyResult ReadLayout(DependencyObject node, bool clipping, CancellationToken token)
    {
        if (node is not FrameworkElement target || PresentationSource.FromVisual(target) is not HwndSource source ||
            !ReferenceEquals(source.RootVisual, window)) return new("LayoutUnavailable");

        var dpi = VisualTreeHelper.GetDpi(target);
        var path = new List<Visual>();
        bool valid = true;
        int? collapsed = null;
        for (Visual? v = target; ; v = VisualTreeHelper.GetParent(v) as Visual)
        {
            token.ThrowIfCancellationRequested();
            if (v == null || VisualTreeHelper.GetEffect(v) != null) return new("LayoutUnavailable");
            if (path.Count == 128) return new("LayoutLimit");
            path.Add(v);
            if (v is UIElement item)
            {
                if (item.Visibility == Visibility.Collapsed) collapsed ??= path.Count - 1;
                if (!item.IsArrangeValid || !item.IsMeasureValid) valid = false;
            }
            if (ReferenceEquals(v, window)) break;
        }
        var facts = new LayoutFacts(target.IsMeasureValid, target.IsArrangeValid, valid && collapsed == null,
            target.IsVisible, dpi.DpiScaleX, dpi.DpiScaleY, collapsed);
        if (!facts.PathValid)
            return clipping ? new(collapsed == null ? "LayoutPending" : "LayoutCollapsed") : new(Layout: facts);

        // Compose the realized visual transforms, including render origins and layout offsets.
        // Avoid asking the app to update the layout or to supply an effect mapping.
        var transforms = new Matrix[path.Count];
        transforms[^1] = Matrix.Identity;
        for (int i = path.Count - 2; i >= 0; i--)
        {
            var matrix = VisualTreeHelper.GetTransform(path[i])?.Value ?? Matrix.Identity;
            var offset = VisualTreeHelper.GetOffset(path[i]);
            matrix.Translate(offset.X, offset.Y);
            matrix.Append(transforms[i + 1]);
            if (!Finite(matrix)) return new("LayoutUnavailable");
            transforms[i] = matrix;
        }
        var m = transforms[0];
        var box = new Rect(target.RenderSize);
        if (clipping) return ClipReport(path, transforms, box, source, target.IsVisible, token);
        var bounds = Rect.Transform(box, m);
        var origin = window.PointToScreen(m.Transform(new Point()));
        if (!Finite(bounds) || !double.IsFinite(origin.X) || !double.IsFinite(origin.Y))
            return new("LayoutUnavailable");
        return new(Layout: facts with
        {
            Actual = new(target.ActualWidth, target.ActualHeight),
            Desired = new(target.DesiredSize.Width, target.DesiredSize.Height),
            Render = new(target.RenderSize.Width, target.RenderSize.Height),
            ToWindow = new(m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY),
            WindowBounds = Box(bounds),
            ScreenOriginPixels = new(origin.X, origin.Y)
        });
    }

    private static bool Finite(Matrix m) => double.IsFinite(m.M11) && double.IsFinite(m.M12) &&
        double.IsFinite(m.M21) && double.IsFinite(m.M22) && double.IsFinite(m.OffsetX) && double.IsFinite(m.OffsetY);

    private static bool Finite(Rect r) => !r.IsEmpty && double.IsFinite(r.X) && double.IsFinite(r.Y) &&
        double.IsFinite(r.Width) && double.IsFinite(r.Height);

    private static LayoutBox Box(Rect b) => new(b.X, b.Y, b.Width, b.Height);

    private PropertyResult ClipReport(List<Visual> path, Matrix[] transforms, Rect box, HwndSource source,
        bool visible, CancellationToken token)
    {
        if (ClientArea(source.Handle) is not { } client) return new("LayoutUnavailable");
        var layers = new List<ClipLayer>();
        var render = new RectangleGeometry(box, 0, 0, new MatrixTransform(transforms[0]));
        var region = Intersect(render, new RectangleGeometry(client));
        for (int i = 0; i < path.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (VisualTreeHelper.GetClip(path[i]) is not { } clip) continue;
            if (layers.Count == 32) return new("LayoutLimit");
            if (clip is not (RectangleGeometry or EllipseGeometry or PathGeometry or StreamGeometry))
                return new("LayoutUnavailable");
            // Operate on a snapshot. Never set Transform on the application's geometry.
            var projected = clip.GetFlattenedPathGeometry(ClipTolerance, ToleranceType.Absolute);
            if (TooComplex(projected)) return new("LayoutLimit");
            var matrix = projected.Transform?.Value ?? Matrix.Identity;
            matrix.Append(transforms[i]);
            projected.Transform = new MatrixTransform(matrix);
            var bounds = projected.Bounds;
            if (!bounds.IsEmpty && !Finite(bounds)) return new("LayoutUnavailable");
            string type = path[i].GetType().Name;
            if (type.Length > 128) return new("LayoutLimit");
            layers.Add(new(i, type, clip.GetType().Name, bounds.IsEmpty ? null : Box(bounds)));
            region = Intersect(region, projected);
            if (TooComplex(region)) return new("LayoutLimit");
        }
        double area = region.GetArea(ClipTolerance, ToleranceType.Absolute);
        if (!double.IsFinite(area) || area < 0 || area > 0 && !Finite(region.Bounds))
            return new("LayoutUnavailable");
        return new(Clipping: new(visible, Box(client), layers, area == 0 ? null : Box(region.Bounds), area));
    }

    private static PathGeometry Intersect(Geometry region, Geometry clip) =>
        Geometry.Combine(region, clip, GeometryCombineMode.Intersect, Transform.Identity, ClipTolerance,
            ToleranceType.Absolute);

    private static bool TooComplex(PathGeometry geometry)
    {
        int points = 0;
        if (geometry.Figures.Count > 128) return true;
        foreach (var figure in geometry.Figures)
            foreach (var segment in figure.Segments)
            {
                points += segment is PolyLineSegment line ? line.Points.Count : 1;
                if (points > 2048) return true;
            }
        return false;
    }

    // A Window's outer bounds can include non-client chrome. Convert both client corners
    // back through the same HWND used for the screen origin.
    private Rect? ClientArea(nint hwnd)
    {
        if (!GetClientRect(hwnd, out var r)) return null;
        var a = new NativePoint { X = r.Left, Y = r.Top };
        var b = new NativePoint { X = r.Right, Y = r.Bottom };
        if (!ClientToScreen(hwnd, ref a) || !ClientToScreen(hwnd, ref b)) return null;
        var rect = new Rect(window.PointFromScreen(new Point(a.X, a.Y)), window.PointFromScreen(new Point(b.X, b.Y)));
        return Finite(rect) ? rect : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; }
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);
}
