using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private PropertyObserver? observing;

    internal WatchReply WatchProperty(string id, WatchRequest request, CancellationToken cancellation)
    {
        window.VerifyAccess();
        if (observing is { } old && (old.History.Expired || !old.Current())) ClearWatch();
        if (request.Action != "start")
        {
            if (observing is not { } active || active.ElementId != id) return new("StaleSubscription");
            var result = active.History.Read(request);
            if (result.Status == "stopped") ClearWatch();
            return result;
        }
        if (observing != null) return new("WatchActive");
        if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
            ResolveVisual(path, visible: true) is not FrameworkElement { IsLoaded: true } target)
            return new("StaleElement");
        if (request.IsVisibility && !CanWatchVisibility(path)) return new("WatchUnavailable");
        var property = request.PropertyName switch
        {
            "Visibility" => UIElement.VisibilityProperty,
            "IsEnabled" => UIElement.IsEnabledProperty,
            "IsHitTestVisible" => UIElement.IsHitTestVisibleProperty,
            "Width" => FrameworkElement.WidthProperty,
            "Height" => FrameworkElement.HeightProperty,
            "MinWidth" => FrameworkElement.MinWidthProperty,
            "MinHeight" => FrameworkElement.MinHeightProperty,
            "MaxWidth" => FrameworkElement.MaxWidthProperty,
            "MaxHeight" => FrameworkElement.MaxHeightProperty,
            "Opacity" => UIElement.OpacityProperty,
            _ => null
        };
        if (property == null || DependencyPropertyDescriptor.FromProperty(property, typeof(FrameworkElement))
            is not { } descriptor || !request.TryRead(WatchValueOf(target, property), out var value))
            return new("WatchUnavailable");
        cancellation.ThrowIfCancellationRequested();
        var next = new PropertyObserver(this, id, path, target, property, descriptor, new(request, value));
        observing = next;
        try
        {
            next.Listen();
            if (next.Current()) return next.History.Started();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ClearWatch();
            return new("WatchUnavailable");
        }
        ClearWatch();
        return new("StaleElement");
    }

    private static bool CanWatchVisibility(VisualAddress path)
    {
        if (path.Parent == null) return false; // The Window must remain available to the connection.
        for (var step = path; step != null; step = step.Parent)
            if (step.Identity is ItemsControl or ItemsPresenter or VirtualizingPanel) return false;
        return true;
    }

    private static object? WatchValueOf(FrameworkElement target, DependencyProperty property)
    {
        var value = target.GetValue(property);
        if (property != UIElement.VisibilityProperty) return value;
        return value switch
        {
            Visibility.Visible => "Visible",
            Visibility.Collapsed => "Collapsed",
            Visibility.Hidden => "Hidden",
            _ => null
        };
    }

    internal void EndWatch()
    {
        if (window.Dispatcher.CheckAccess()) ClearObservations();
        else if (!window.Dispatcher.HasShutdownStarted)
            _ = window.Dispatcher.InvokeAsync(ClearObservations, DispatcherPriority.Send);
    }

    private void ClearObservations()
    {
        ClearWatch();
        EndBindingMonitor();
    }

    private void ClearWatch()
    {
        var old = observing;
        observing = null;
        old?.Detach();
    }

    private sealed class PropertyObserver(WindowInspection owner, string id, VisualAddress path,
        FrameworkElement element, DependencyProperty property, DependencyPropertyDescriptor descriptor,
        WatchHistory history)
    {
        internal string ElementId { get; } = id;
        internal WatchHistory History { get; } = history;
        private readonly DispatcherTimer expiry = new(DispatcherPriority.Normal, element.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(WatchHistory.Lifetime) };
        private static readonly DependencyPropertyDescriptor Opacity =
            DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(UIElement));
        private readonly List<UIElement> visibilityGuards = [];
        private bool listening;
        private bool VisibilityWatch => property == UIElement.VisibilityProperty;

        internal void Listen()
        {
            descriptor.AddValueChanged(element, Changed);
            listening = true;
            path.ObserveData(ContextChanged);
            element.IsVisibleChanged += VisibilityChanged;
            if (VisibilityWatch)
            {
                PresentationSource.AddSourceChangedHandler(element, SourceChanged);
                for (var step = path; step != null; step = step.Parent)
                {
                    if (step.Identity is not UIElement node) continue;
                    Opacity.AddValueChanged(node, OpacityChanged);
                    visibilityGuards.Add(node);
                    if (!ReferenceEquals(node, element)) node.IsVisibleChanged += ContextChanged;
                }
            }
            element.Unloaded += Unloaded;
            element.Dispatcher.ShutdownStarted += Expire;
            expiry.Tick += Expire;
            expiry.Start();
        }

        internal bool Current() => ReferenceEquals(owner.observing, this) && element.IsLoaded &&
            !path.RequiresCustomChildren() && (VisibilityWatch ? CurrentVisibility() :
                ReferenceEquals(owner.ResolveVisual(path, visible: true), element) && owner.TreeRoot(ElementId)?.Identity == element);

        private bool CurrentVisibility() => !path.Protected && path.Parent is { } parent &&
            owner.ResolveVisual(parent, visible: true) != null && ReferenceEquals(path.Current(), element) &&
            element.Opacity > 0 && (element.Visibility != Visibility.Visible || element.IsVisible) &&
            (owner.tree.Find(ElementId) is { } treePath ? ReferenceEquals(treePath, path) :
                owner.selections.TryGetValue(ElementId, out var selected) &&
                (selected.Binding is not { } binding || !binding.MetadataOnly && binding.IsCurrent(element)));

        private void Changed(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(owner.observing, this)) return;
            try
            {
                if (Current() && History.Record(WatchValueOf(element, property))) return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // A transient visual change must not fail the application's property callback.
            }
            End();
        }

        private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (!VisibilityWatch || !Current()) End();
        }

        private void OpacityChanged(object? sender, EventArgs args)
        {
            if (!Current()) End();
        }

        // WPF can coalesce Unloaded when the same element returns within a Dispatcher turn.
        private void SourceChanged(object sender, SourceChangedEventArgs args) => End();
        private void Unloaded(object sender, RoutedEventArgs args) => End();
        private void Expire(object? sender, EventArgs args) => End();
        private void ContextChanged(object sender, DependencyPropertyChangedEventArgs args) => End();

        private void End()
        {
            if (ReferenceEquals(owner.observing, this)) owner.ClearWatch();
        }

        internal void Detach()
        {
            expiry.Stop();
            expiry.Tick -= Expire;
            element.Dispatcher.ShutdownStarted -= Expire;
            element.Unloaded -= Unloaded;
            element.IsVisibleChanged -= VisibilityChanged;
            if (VisibilityWatch) PresentationSource.RemoveSourceChangedHandler(element, SourceChanged);
            foreach (var node in visibilityGuards)
            {
                Opacity.RemoveValueChanged(node, OpacityChanged);
                if (!ReferenceEquals(node, element)) node.IsVisibleChanged -= ContextChanged;
            }
            visibilityGuards.Clear();
            path.ReleaseData(ContextChanged);
            if (listening) descriptor.RemoveValueChanged(element, Changed);
        }
    }
}
