using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfDevTools.Inspector;

internal sealed record ElementImage(string? Error, byte[]? Png = null, int PixelWidth = 0, int PixelHeight = 0,
    double DpiScaleX = 0, double DpiScaleY = 0)
{
    internal const int MaxPixels = 2_097_152;
    internal const int MaxSide = 4096;
    internal const int MaxPngBytes = 1024 * 1024;
}

public sealed partial class WindowInspection
{
    internal ElementImage Capture(string id, CancellationToken token)
    {
        window.VerifyAccess();
        token.ThrowIfCancellationRequested();
        try
        {
            if (RequiresCustomChildren(id)) return new("CaptureUnavailable");
            var anchor = TreeRoot(id);
            if (anchor == null || ResolveVisual(anchor) is not { } node) return Stale();
            if (node is not FrameworkElement target || target == window || !Available(target) ||
                PresentationSource.FromVisual(target) is not HwndSource source ||
                !ReferenceEquals(source.RootVisual, window)) return new("CaptureUnavailable");

            var dpi = VisualTreeHelper.GetDpi(target);
            var box = new Rect(target.RenderSize);
            double w = Math.Ceiling(box.Width * dpi.DpiScaleX), h = Math.Ceiling(box.Height * dpi.DpiScaleY);
            if (!Finite(box) || !(w > 0 && h > 0)) return new("CaptureUnavailable");
            if (w > ElementImage.MaxSide || h > ElementImage.MaxSide || w * h > ElementImage.MaxPixels)
                return new("CaptureLimit");

            if (!InView(target, box, source, token, out var placement) || !VerifiedSubtree(target, token))
                return new("CaptureUnavailable");
            token.ThrowIfCancellationRequested();
            var image = RenderElement(target, placement, box, dpi, (int)w, (int)h, token);
            token.ThrowIfCancellationRequested();
            return ReferenceEquals(ResolveVisual(anchor, visible: true), target) ? image : Stale();
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException or AccessViolationException))
        {
            return new("CaptureUnavailable");
        }

        ElementImage Stale()
        {
            tree.Forget(id);
            selections.Remove(id);
            return new("StaleElement");
        }
    }

    // Bound the entire render box before acquiring any pixels. A VisualBrush
    // honors the selected element's own clip, but cannot infer ancestor clips.
    private bool InView(FrameworkElement target, Rect box, HwndSource source, CancellationToken token,
        out Matrix placement)
    {
        placement = Matrix.Identity;
        Matrix path = Matrix.Identity;
        Visual? current = target;
        for (int depth = 0; current != null && depth < 128; depth++)
        {
            token.ThrowIfCancellationRequested();
            if (!PlainVisual(current)) return false;
            var bounds = Rect.Transform(box, path);
            if (!Finite(bounds)) return false;
            if (current != target)
            {
                if (VisualTreeHelper.GetOpacity(current) != 1) return false;
                if (VisualTreeHelper.GetClip(current) is { } clip &&
                    (clip is not RectangleGeometry { RadiusX: 0, RadiusY: 0 } rect ||
                    !rect.Transform.Value.IsIdentity || !rect.Rect.Contains(bounds))) return false;
            }
            if (current == window) return ClientArea(source.Handle) is { } client && client.Contains(bounds);
            var local = VisualTreeHelper.GetTransform(current)?.Value ?? Matrix.Identity;
            var offset = VisualTreeHelper.GetOffset(current);
            local.Translate(offset.X, offset.Y);
            if (!Finite(local) || !local.HasInverse) return false;
            if (current == target) placement = local;
            path.Append(local);
            current = VisualTreeHelper.GetParent(current) as Visual;
        }
        return false;
    }

    private static bool PlainVisual(Visual v)
    {
        if (v is HwndHost or MediaElement or Viewport3D or Popup ||
            v is UIElement ui && (!ui.IsArrangeValid || !ui.IsMeasureValid || !ui.IsVisible || ui.HasAnimatedProperties) ||
            VisualTreeHelper.GetOpacity(v) <= 0 || VisualTreeHelper.GetEffect(v) != null ||
            VisualTreeHelper.GetCacheMode(v) != null || VisualTreeHelper.GetOpacityMask(v) != null) return false;
        if (VisualTreeHelper.GetClip(v) is { } clip && (clip is not RectangleGeometry ||
            clip.HasAnimatedProperties || !FixedTransform(clip.Transform, 0))) return false;
        return FixedTransform(VisualTreeHelper.GetTransform(v), 0);
    }

    private static bool FixedTransform(Transform? transform, int depth)
    {
        if (transform == null) return true;
        if (depth > 8 || transform.HasAnimatedProperties) return false;
        if (transform is TransformGroup group)
            return group.Children.Count <= 16 && group.Children.All(item => FixedTransform(item, depth + 1));
        return transform is TranslateTransform or RotateTransform or ScaleTransform or SkewTransform or MatrixTransform;
    }

    private static bool VerifiedSubtree(Visual root, CancellationToken token)
    {
        int nodes = MaxNodes, budget = 8192;
        return Inspect(root, 0);

        bool Inspect(Visual v, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > MaxDepth || --nodes < 0 || SkipChildren(v, true) != null || !PlainVisual(v) ||
                !RecordedDrawing.CanRender(v, ref budget, token)) return false;
            int count = VisualTreeHelper.GetChildrenCount(v);
            if (count < 0 || count > nodes) return false;
            for (int i = 0; i < count; i++)
                if (VisualTreeHelper.GetChild(v, i) is not Visual child || !Inspect(child, depth + 1)) return false;
            return true;
        }
    }

    private static ElementImage RenderElement(FrameworkElement target, Matrix placement, Rect box,
        DpiScale dpi, int width, int height, CancellationToken token)
    {
        // VisualBrush uses the visual's parent coordinates. Undo the layout offset
        // and transform to produce an element-local PNG, including transparent areas.
        var view = Rect.Transform(box, placement);
        placement.Invert();
        if (!Finite(view) || !Finite(placement) || view.Width <= 0 || view.Height <= 0)
            return new("CaptureUnavailable");
        var source = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var brush = new VisualBrush
        {
            AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = view, Stretch = Stretch.Fill, TileMode = TileMode.None
        };
        try
        {
            brush.Visual = target;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.PushClip(new RectangleGeometry(box));
                drawing.PushTransform(new MatrixTransform(placement));
                drawing.DrawRectangle(brush, null, view);
                drawing.Pop();
                drawing.Pop();
            }
            token.ThrowIfCancellationRequested();
            source.Render(visual);
        }
        finally { brush.Visual = null; }
        token.ThrowIfCancellationRequested();
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        if (stream.Length > ElementImage.MaxPngBytes) return new("CaptureLimit");
        return new(null, stream.ToArray(), width, height, dpi.DpiScaleX, dpi.DpiScaleY);
    }
}
