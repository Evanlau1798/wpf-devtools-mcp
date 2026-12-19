using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    internal Task<ScrollReport> Scroll(string elementId, Func<bool> peer, CancellationToken token, bool nested) =>
        new WpfScroll(this, window.Dispatcher, elementId, peer, nested).Run(token);

    private sealed class WpfScroll(WindowInspection owner, Dispatcher dispatcher, string id, Func<bool> peer, bool nested)
        : ScrollAttempt
    {
        private FrameworkElement? field;
        private readonly List<(ScrollViewer Viewer, ScrollContentPresenter Viewport)> layers = [];
        private VisualAddress? path;
        private DataContextWatch? watch;

        protected override bool Enqueue(Action action) => !dispatcher.HasShutdownStarted &&
            dispatcher.InvokeAsync(action, DispatcherPriority.Background).Status != DispatcherOperationStatus.Aborted;

        protected override string? Select()
        {
            if (!peer() || owner.RequiresCustomChildren(id) || owner.TreeRoot(id) is not { } address ||
                owner.ResolveVisual(address, visible: true) is not FrameworkElement { IsLoaded: true } target)
                return "StaleElement";
            ScrollContentPresenter? viewport = null;
            int expected = nested ? 2 : 1;
            for (var step = address.Parent; step != null; step = step.Parent)
            {
                if (step.Identity is ScrollContentPresenter presenter)
                {
                    if (viewport != null) return "ScrollUnavailable";
                    viewport = presenter;
                }
                if (step.Identity is ScrollViewer container)
                {
                    if (layers.Count == expected || viewport == null || !ReferenceEquals(viewport.TemplatedParent, container))
                        return "ScrollUnavailable";
                    layers.Add((container, viewport));
                    viewport = null;
                }
            }
            if (layers.Count != expected || viewport != null || !Unclipped(address)) return "ScrollUnavailable";
            path = address;
            field = target;
            watch = new(target);
            return null;
        }

        protected override bool Current() => field is { IsLoaded: true } && watch?.Matches(field) == true &&
            peer() && path != null && !path.RequiresCustomChildren() &&
            ReferenceEquals(owner.TreeRoot(id)?.Identity, field) &&
            ReferenceEquals(owner.ResolveVisual(path, visible: true), field) &&
            layers.All(layer => ReferenceEquals(layer.Viewport.TemplatedParent, layer.Viewer)) && Unclipped(path);

        private bool Unclipped(VisualAddress address)
        {
            for (var step = address; step != null; step = step.Parent)
            {
                if (ReferenceEquals(step.Identity, layers[^1].Viewport)) return true;
                if (step.Identity is UIElement { Clip: not null }) return false;
            }
            return false;
        }

        protected override ScrollPosition? Position()
        {
            if (field is not { IsArrangeValid: true, IsMeasureValid: true }) return null;
            ScrollPosition? position = null;
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                var (viewer, viewport) = layers[i];
                if (!viewport.IsArrangeValid || !viewport.IsMeasureValid ||
                    !viewer.IsArrangeValid || !viewer.IsMeasureValid) return null;
                // Measure the selected field in each presenter, not the size or position of the inner viewer.
                var rect = field.TransformToAncestor(viewport).TransformBounds(new Rect(field.RenderSize));
                position = new(viewer.HorizontalOffset, viewer.VerticalOffset, viewport.ActualWidth, viewport.ActualHeight,
                    new(rect.X, rect.Y, rect.Width, rect.Height), viewer.CanContentScroll ? "content" : "dip", position);
            }
            return position;
        }

        protected override void Request() => field!.BringIntoView();
        protected override void Release() => watch?.Dispose();
    }
}
