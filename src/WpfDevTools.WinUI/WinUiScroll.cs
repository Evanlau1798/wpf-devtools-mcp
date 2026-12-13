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
        private ScrollViewer? viewer;
        private ScrollContentPresenter? viewport;

        protected override bool Enqueue(Action action) => owner.queue.TryEnqueue(() => action());

        protected override string? Select()
        {
            active = owner.selected;
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                !connected() || !active.CurrentForScroll()) return "StaleElement";
            (viewer, viewport) = Containers(active.Field);
            return viewer == null || viewport == null ? "ScrollUnavailable" : null;
        }

        private (ScrollViewer?, ScrollContentPresenter?) Containers(FrameworkElement field)
        {
            ScrollViewer? container = null;
            ScrollContentPresenter? presenter = null;
            DependencyObject? node = field;
            for (int i = 0; i < 128 && node is UIElement ui; i++)
            {
                if (ui.Projection != null || ui.Transform3D != null || ui is ScrollView) return default;
                if (presenter == null && ui is not ScrollContentPresenter && ui.Clip != null) return default;
                if (!ReferenceEquals(node, field))
                {
                    if (node is ScrollContentPresenter p)
                    {
                        if (presenter != null) return default;
                        presenter = p;
                    }
                    if (node is ScrollViewer v)
                    {
                        if (container != null || presenter == null || v.ZoomFactor != 1) return default;
                        container = v;
                    }
                }
                if (ReferenceEquals(node, owner.Root)) return (container, presenter);
                node = VisualTreeHelper.GetParent(node);
            }
            return default;
        }

        protected override bool Current() => connected() && active?.CurrentForScroll() == true &&
            Containers(active.Field) == (viewer, viewport);

        protected override ScrollPosition? Position()
        {
            var field = active!.Field;
            var size = field.RenderSize;
            var rect = field.TransformToVisual(viewport).TransformBounds(new Rect(0, 0, size.Width, size.Height));
            return new(viewer!.HorizontalOffset, viewer.VerticalOffset, viewer.ViewportWidth, viewer.ViewportHeight,
                new(rect.X, rect.Y, rect.Width, rect.Height), "dip");
        }

        protected override void Request() =>
            active!.Field.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });

        protected override void Release() { }
    }
}
