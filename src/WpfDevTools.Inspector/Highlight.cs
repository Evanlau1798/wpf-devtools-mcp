using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private HighlightRing? highlight;

    internal string Highlight(string id, int milliseconds, CancellationToken token)
    {
        window.VerifyAccess();
        token.ThrowIfCancellationRequested();
        if (milliseconds == 0)
        {
            if (highlight?.Id != id) return "Inactive";
            ClearHighlight();
            return "Cleared";
        }

        HighlightRing? next = null;
        try
        {
            if (RequiresCustomChildren(id)) return "HighlightUnavailable";
            var address = TreeRoot(id);
            if (address == null || ResolveVisual(address) is not { } visual) return Stale();
            if (visual is not FrameworkElement element || !CanMark(element) ||
                AdornerLayer.GetAdornerLayer(element) is not { } layer)
                return "HighlightUnavailable";

            token.ThrowIfCancellationRequested();
            ClearHighlight();
            if (!ReferenceEquals(ResolveVisual(address), element)) return Stale();
            next = new HighlightRing(this, id, address, element, layer, milliseconds);
            highlight = next;
            next.Add();
            token.ThrowIfCancellationRequested();
            if (highlight == next && next.Current()) return "Added";
            return Stale();
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or AccessViolationException))
        {
            if (next != null && highlight == next) ClearHighlight();
            return "HighlightUnavailable";
        }

        string Stale()
        {
            if (highlight?.Id == id) ClearHighlight();
            tree.Forget(id);
            selections.Remove(id);
            return "StaleElement";
        }
    }

    private static bool CanMark(FrameworkElement element) => element is not (Adorner or AdornerLayer) &&
        element is { IsVisible: true, IsLoaded: true, IsArrangeValid: true, IsMeasureValid: true,
            RenderSize.Width: > 0, RenderSize.Height: > 0 };

    internal void EndHighlight()
    {
        // A broken pipe or a stopped host can end a session on a worker thread.
        if (window.Dispatcher.CheckAccess()) ClearHighlight();
        else if (!window.Dispatcher.HasShutdownStarted)
            _ = window.Dispatcher.InvokeAsync(ClearHighlight, DispatcherPriority.Send);
    }

    private void ClearHighlight()
    {
        var old = highlight;
        highlight = null;
        old?.Remove();
    }

    private sealed class HighlightRing : Adorner
    {
        private readonly WindowInspection owner;
        private readonly VisualAddress address;
        private readonly FrameworkElement target;
        private readonly AdornerLayer layer;
        private readonly DispatcherTimer expiry;

        internal string Id { get; }

        internal HighlightRing(WindowInspection owner, string id, VisualAddress address, FrameworkElement target,
            AdornerLayer layer, int milliseconds) : base(target)
        {
            this.owner = owner;
            this.address = address;
            this.target = target;
            this.layer = layer;
            Id = id;
            Focusable = false;
            IsHitTestVisible = false;
            IsEnabled = false;
            IsClipEnabled = true;
            expiry = new DispatcherTimer(DispatcherPriority.Normal, target.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(milliseconds)
            };
        }

        internal void Add()
        {
            layer.Add(this);
            target.IsVisibleChanged += Changed;
            target.DataContextChanged += Changed;
            target.Unloaded += UnloadedElement;
            target.LayoutUpdated += CheckPlacement;
            expiry.Tick += Expired;
            expiry.Start();
        }

        internal bool Current() => ReferenceEquals(owner.ResolveVisual(address), target) &&
            target.IsLoaded && target.IsVisible && ReferenceEquals(AdornerLayer.GetAdornerLayer(target), layer);

        private void CheckPlacement(object? sender, EventArgs e)
        {
            try
            {
                if (Current()) return;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { }
            Retire();
        }

        private void Expired(object? sender, EventArgs e) => Remove();
        private void Changed(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.Property == FrameworkElement.DataContextProperty) Retire();
            else Remove();
        }

        private void UnloadedElement(object sender, RoutedEventArgs e) => Retire();

        private void Retire()
        {
            // Returning to the same record later cannot revive an observed transition.
            owner.tree.Forget(Id);
            owner.selections.Remove(Id);
            Remove();
        }

        internal void Remove()
        {
            if (owner.highlight == this) owner.highlight = null;
            expiry.Stop();
            expiry.Tick -= Expired;
            target.LayoutUpdated -= CheckPlacement;
            target.Unloaded -= UnloadedElement;
            target.DataContextChanged -= Changed;
            target.IsVisibleChanged -= Changed;
            layer.Remove(this);
        }

        protected override void OnRender(DrawingContext context)
        {
            double width = RenderSize.Width, height = RenderSize.Height;
            double inset = Math.Min(2, Math.Min(width, height) / 4);
            if (inset <= 0) return;
            var box = new Rect(inset, inset, width - 2 * inset, height - 2 * inset);
            context.DrawRectangle(null, new Pen(Brushes.Black, 2 * inset), box);
            context.DrawRectangle(null, new Pen(Brushes.White, inset), box);
        }
    }
}
