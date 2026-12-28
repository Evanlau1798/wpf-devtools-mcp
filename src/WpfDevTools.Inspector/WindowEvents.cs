using System.Windows;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record PendingEvent(string Id, string Element, RoutedEvent Signal, string? Owner,
        DataContextWatch Watch, long Started);
    private PendingEvent? pendingEvent;
    private DispatcherTimer? dispatchExpiry;

    private PendingEvent? TakeDispatch()
    {
        var prior = pendingEvent;
        pendingEvent = null;
        if (dispatchExpiry != null)
        {
            dispatchExpiry.Stop();
            dispatchExpiry.Tick -= DispatchExpired;
            dispatchExpiry = null;
        }
        return prior;
    }

    private void DispatchExpired(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, dispatchExpiry)) ClearDispatch();
    }

    private void ClearDispatch()
    {
        TakeDispatch()?.Watch.Dispose();
    }

    internal RoutedReport Events(string id, RoutedQuery request, Func<bool> peer, CancellationToken cancellation)
    {
        window.VerifyAccess();
        var pending = TakeDispatch();
        bool fire = request.DispatchId != null;
        bool dispatched = false;
        var stale = new RoutedReport(fire ? "StaleDispatch" : "StaleElement");
        try
        {
            if (!fire) pending?.Watch.Dispose();
            if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
                ResolveVisual(path, visible: true) is not FrameworkElement field ||
                !peer() || cancellation.IsCancellationRequested) return stale;
            bool Current() => !cancellation.IsCancellationRequested && peer() &&
                ReferenceEquals(ResolveVisual(path, visible: true), field);
            if (fire)
            {
                if (pending == null || pending.Id != request.DispatchId || pending.Element != id ||
                    pending.Signal.Name != request.EventName || pending.Owner != request.OwnerType ||
                    Environment.TickCount64 - pending.Started >= 60_000 || !pending.Watch.Matches(field) ||
                    !Current()) return stale;
                var args = new RoutedEventArgs(pending.Signal, field);
                dispatched = true;
                field.RaiseEvent(args);
                return Current() && pending.Watch.Matches(field)
                    ? new("Raised", Handled: args.Handled) : new("DispatchInterrupted");
            }

            var inventory = ReadHandlers(field, request, cancellation, out var signal);
            if (!Current()) return stale;
#if !NET8_0
            if (inventory is { Status: "Observed", Unavailable.Length: 0 } &&
                signal?.HandlerType == typeof(RoutedEventHandler) &&
                signal != FrameworkElement.LoadedEvent && signal != FrameworkElement.UnloadedEvent)
            {
                string key = Guid.NewGuid().ToString("N");
                var timer = new DispatcherTimer(DispatcherPriority.Normal, field.Dispatcher)
                    { Interval = TimeSpan.FromSeconds(60) };
                var watch = new DataContextWatch(field, () =>
                {
                    if (pendingEvent?.Id == key) ClearDispatch();
                });
                pendingEvent = new(key, id, signal, request.OwnerType, watch, Environment.TickCount64);
                dispatchExpiry = timer;
                timer.Tick += DispatchExpired;
                timer.Start();
                return inventory with { DispatchId = key };
            }
#endif
            return inventory;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            if (!fire) ClearDispatch();
            return new(dispatched ? "DispatchInterrupted" : fire ? "StaleDispatch" : "EventsUnavailable");
        }
        finally
        {
            if (fire) pending?.Watch.Dispose();
        }
    }
}
