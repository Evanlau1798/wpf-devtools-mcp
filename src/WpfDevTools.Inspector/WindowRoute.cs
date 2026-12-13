using System.Windows;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private RouteObserver? routeObserver;

    internal RouteReply TraceRoute(string id, RouteRequest request, CancellationToken token)
    {
        window.VerifyAccess();
        if (routeObserver is { } old && (old.Log.Expired || !old.Current())) ClearRoute();
        if (request.Action != "start")
        {
            if (routeObserver is not { } active || active.ElementId != id) return new("StaleSubscription");
            var result = active.Log.Read(request);
            if (result.Status == "stopped") ClearRoute();
            return result;
        }
        if (routeObserver != null) return new("TraceActive");
        if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
            ResolveVisual(path, visible: true) is not FrameworkElement field) return new("StaleElement");
        try
        {
            var error = FindEvent(request.EventName, request.OwnerType, "TraceUnavailable", out var signal);
            if (error != null) return new(error);
            token.ThrowIfCancellationRequested();
            var log = new RouteLog(request, signal.OwnerType.FullName!, signal.RoutingStrategy.ToString());
            var observer = new RouteObserver(this, id, path, field, signal, log);
            routeObserver = observer;
            observer.Listen();
            if (observer.Current()) return log.Started();
            ClearRoute();
            return new("StaleElement");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            ClearRoute();
            return new("TraceUnavailable");
        }
    }

    private void ClearRoute()
    {
        var observer = routeObserver;
        routeObserver = null;
        observer?.Detach();
    }

    private sealed class RouteObserver(WindowInspection owner, string id, VisualAddress path,
        FrameworkElement field, RoutedEvent signal, RouteLog log)
    {
        internal string ElementId { get; } = id;
        internal RouteLog Log { get; } = log;
        private readonly Dictionary<UIElement, int> nodes = new(ReferenceEqualityComparer.Instance);
        private readonly DispatcherTimer timer = new(DispatcherPriority.Normal, field.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(RouteLog.Lifetime) };

        internal bool Current() => ReferenceEquals(owner.routeObserver, this) && field.IsLoaded &&
            !path.RequiresCustomChildren() && ReferenceEquals(owner.ResolveVisual(path, visible: true), field) &&
            owner.TreeRoot(ElementId)?.Identity == field;

        internal void Listen()
        {
            int distance = 0;
            for (var step = path; step != null; step = step.Parent, distance++)
            {
                if (distance >= 128) throw new InvalidOperationException();
                if (step.Identity is UIElement target)
                {
                    target.AddHandler(signal, (RoutedEventHandler)Visit, true);
                    nodes.Add(target, distance);
                }
                if (signal.RoutingStrategy == RoutingStrategy.Direct) break;
            }
            field.DataContextChanged += Invalid;
            field.IsVisibleChanged += Invalid;
            field.Unloaded += Unloaded;
            timer.Tick += Expired;
            field.Dispatcher.ShutdownStarted += Expired;
            timer.Start();
        }

        private void Visit(object sender, RoutedEventArgs args)
        {
            if (!ReferenceEquals(owner.routeObserver, this) || !ReferenceEquals(args.OriginalSource, field) ||
                sender is not UIElement current || !nodes.TryGetValue(current, out var distance)) return;
            try
            {
                if (Current() && !Log.Expired)
                {
                    Log.Record(distance, args.Handled);
                    return;
                }
            }
            catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException)) { }
            End();
        }

        private void Invalid(object sender, DependencyPropertyChangedEventArgs args) => End();
        private void Expired(object? sender, EventArgs args) => End();
        private void Unloaded(object sender, RoutedEventArgs args) => End();
        private void End()
        {
            if (ReferenceEquals(owner.routeObserver, this)) owner.ClearRoute();
        }

        internal void Detach()
        {
            timer.Stop();
            timer.Tick -= Expired;
            field.Dispatcher.ShutdownStarted -= Expired;
            field.Unloaded -= Unloaded;
            field.DataContextChanged -= Invalid;
            field.IsVisibleChanged -= Invalid;
            foreach (var node in nodes.Keys) node.RemoveHandler(signal, (RoutedEventHandler)Visit);
            nodes.Clear();
        }
    }
}
