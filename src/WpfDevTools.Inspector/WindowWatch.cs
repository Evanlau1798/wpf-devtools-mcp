using System.ComponentModel;
using System.Windows;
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
        var property = request.PropertyName switch
        {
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
            is not { } descriptor || !request.TryRead(target.GetValue(property), out double value))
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
        private bool listening;

        internal void Listen()
        {
            descriptor.AddValueChanged(element, Changed);
            listening = true;
            element.DataContextChanged += ContextChanged;
            element.IsVisibleChanged += ContextChanged;
            element.Unloaded += Unloaded;
            element.Dispatcher.ShutdownStarted += Expire;
            expiry.Tick += Expire;
            expiry.Start();
        }

        internal bool Current() => ReferenceEquals(owner.observing, this) && element.IsLoaded &&
            !path.RequiresCustomChildren() && ReferenceEquals(owner.ResolveVisual(path, visible: true), element) &&
            owner.TreeRoot(ElementId)?.Identity == element;

        private void Changed(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(owner.observing, this)) return;
            try
            {
                if (Current() && History.Record(element.GetValue(property))) return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // A transient visual change must not fail the application's property callback.
            }
            End();
        }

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
            element.IsVisibleChanged -= ContextChanged;
            element.DataContextChanged -= ContextChanged;
            if (listening) descriptor.RemoveValueChanged(element, Changed);
        }
    }
}
