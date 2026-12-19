using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal Task<ScrollReport> Scroll(WinUiMessage request, Func<bool> connected, CancellationToken token) =>
        new SdkScroll(this, request, connected).Run(token);

    private sealed class SdkScroll(WinUiElements owner, WinUiMessage request, Func<bool> connected)
        : ScrollAttempt
    {
        private Selection? active;
        private readonly List<(ScrollViewer Viewer, ScrollContentPresenter Viewport)> layers = [];
        private readonly int expected = request.Method == "nestedScroll" ? 2 : 1;

        protected override bool Enqueue(Action action) => owner.queue.TryEnqueue(() => action());

        protected override string? Select()
        {
            active = owner.selected;
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                !connected() || !active.CurrentForScroll()) return "StaleElement";
            return CheckLayers(active.Field, capture: true) ? null : "ScrollUnavailable";
        }

        private bool CheckLayers(FrameworkElement field, bool capture)
        {
            int count = 0;
            ScrollContentPresenter? presenter = null;
            DependencyObject? node = field;
            for (int i = 0; i < 128 && node is UIElement ui; i++)
            {
                if (ui.Projection != null || ui.Transform3D != null || ui is ScrollView) return false;
                if (count < expected && ui is not ScrollContentPresenter && ui.Clip != null) return false;
                if (!ReferenceEquals(node, field))
                {
                    if (node is ScrollContentPresenter p)
                    {
                        if (presenter != null || count >= expected) return false;
                        presenter = p;
                    }
                    if (node is ScrollViewer v)
                    {
                        if (count >= expected || presenter == null || v.ZoomFactor != 1 ||
                            !CoversViewport(presenter, v)) return false;
                        if (expected == 2 && (v.Content is not UIElement content ||
                            !ReferenceEquals(presenter.Content, content))) return false;
                        if (capture) layers.Add((v, presenter));
                        else if (!ReferenceEquals(layers[count].Viewer, v) ||
                            !ReferenceEquals(layers[count].Viewport, presenter)) return false;
                        count++;
                        presenter = null;
                    }
                }
                if (ReferenceEquals(node, owner.Root)) return count == expected && presenter == null;
                node = VisualTreeHelper.GetParent(node);
            }
            return false;
        }

        // The framework normally clips each presenter to its viewport. A narrower
        // application clip can hide a target even when its DIP bounds fit.
        private static bool CoversViewport(ScrollContentPresenter presenter, ScrollViewer viewer)
        {
            if (presenter.Clip is not { } clip) return true;
            var rect = clip.Rect;
            return clip.Transform == null && rect.Left <= .05 && rect.Top <= .05 &&
                rect.Right >= viewer.ViewportWidth - .05 && rect.Bottom >= viewer.ViewportHeight - .05;
        }

        protected override bool Current() => connected() && active?.CurrentForScroll() == true &&
            CheckLayers(active.Field, capture: false);

        protected override ScrollPosition? Position()
        {
            var field = active!.Field;
            var size = field.RenderSize;
            var frame = new Rect(0, 0, size.Width, size.Height);
            ScrollPosition? position = null;
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                var (viewer, viewport) = layers[i];
                var rect = field.TransformToVisual(viewport).TransformBounds(frame);
                position = new(viewer.HorizontalOffset, viewer.VerticalOffset, viewer.ViewportWidth, viewer.ViewportHeight,
                    new(rect.X, rect.Y, rect.Width, rect.Height), "dip", position);
            }
            return position;
        }

        protected override void Request() =>
            active!.Field.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });

        protected override void Release() { }
    }
}
