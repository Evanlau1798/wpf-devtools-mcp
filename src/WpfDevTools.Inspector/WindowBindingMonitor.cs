using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

internal sealed record BindingNotice(long Sequence,
    [property: System.Text.Json.Serialization.JsonRequired] long ElapsedMs, string BindingStatus,
    [property: System.Text.Json.Serialization.JsonRequired] bool UsingFallback);

internal sealed record BindingHistory(string Status, string? SubscriptionId = null, string? PropertyName = null,
    string? Initial = null, bool? InitialUsingFallback = null, string? Current = null, bool? CurrentUsingFallback = null,
    long ElapsedMs = 0, long LastSequence = 0, long Missed = 0, BindingNotice[]? Changes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BindingPartId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PartIndex = null)
{
    internal static bool Available(WatchRequest request) =>
        request.PropertyName is { Length: > 0 and <= 512 } name && !string.IsNullOrWhiteSpace(name) &&
        (request.BindingPartId == null || ModelPages.Key(request.BindingPartId)) && request.ValidCursor();

    internal bool Valid(WatchRequest request, bool synchronousOnly = false)
    {
        if (!Available(request)) return false;
        if (Changes == null)
            return this == new BindingHistory(Status) && Status switch
            {
                "WatchActive" or "WatchUnavailable" or "StaleElement" or "AmbiguousProperty" => request.Action == "start",
                "StaleSubscription" or "InvalidSequence" => request.Action != "start",
                _ => false
            };
        if (synchronousOnly && (BindingPartId != null || Initial == "AsyncRequestPending" || Current == "AsyncRequestPending" ||
            Changes.Any(c => c?.BindingStatus == "AsyncRequestPending"))) return false;
        if (!ModelPages.Key(SubscriptionId) || PropertyName != request.PropertyName ||
            BindingPartId != request.BindingPartId ||
            (BindingPartId == null ? PartIndex != null : PartIndex is not (>= 1 and <= 63)) ||
            !Known(Initial) || !Known(Current) || InitialUsingFallback == null || CurrentUsingFallback == null ||
            ElapsedMs is < 0 or >= WatchHistory.Lifetime || LastSequence < request.AfterSequence ||
            Missed != Math.Max(0, LastSequence - request.AfterSequence - WatchHistory.Capacity) ||
            Changes.Length != LastSequence - request.AfterSequence - Missed) return false;
        if (request.Action == "start")
            return Status == "started" && LastSequence == 0 && Initial == Current &&
                InitialUsingFallback == CurrentUsingFallback;
        if (SubscriptionId != request.SubscriptionId ||
            Status != (request.Action == "stop" ? "stopped" : "active")) return false;
        long prior = 0, sequence = request.AfterSequence + Missed;
        foreach (var change in Changes)
        {
            if (change == null || change.Sequence != ++sequence || !Known(change.BindingStatus) ||
                change.ElapsedMs < prior || change.ElapsedMs > ElapsedMs) return false;
            prior = change.ElapsedMs;
        }
        return true;
    }

    internal static bool Known(string? status) => status is "Active" or "PathError" or "UpdateSourceError" or
        "UpdateTargetError" or "Inactive" or "Unattached" or "AsyncRequestPending";
}

// This event runs inside the binding engine before the effective DP is invalidated.
// Never query the target or the source in that callback. Revalidate before delivery.
public sealed partial class WindowInspection
{
    private BindingMonitor? bindingMonitor;

    internal static bool SynchronousBindingStatusAvailable => BindingMonitor.SynchronousOnly && BindingMonitor.Supported;

    internal BindingHistory WatchBinding(string id, WatchRequest request, CancellationToken token)
    {
        window.VerifyAccess();
        token.ThrowIfCancellationRequested();
        if (bindingMonitor is { } old && !old.Current()) EndBindingMonitor();
        if (request.Action != "start")
        {
            if (bindingMonitor is not { } active || active.Id != id) return new("StaleSubscription");
            var page = active.Read(request);
            if (page.Status == "stopped") EndBindingMonitor();
            return page;
        }
        if (bindingMonitor != null) return new("WatchActive");
        if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
            ResolveVisual(path, visible: true) is not FrameworkElement { IsLoaded: true } element)
            return new("StaleElement");
        try
        {
            if (!BindingMonitor.Supported || BindingMonitor.SynchronousOnly && request.BindingPartId != null ||
                PropertyIndex.Open(request.PropertyName, token, out var properties) != null)
                return new("WatchUnavailable");
            if (properties.Resolve(element, out var resolved) == "AmbiguousProperty") return new("AmbiguousProperty");
            if (resolved == null) return new("WatchUnavailable");
            var part = request.BindingPartId == null ? null : SelectPart(id, element, resolved.Id, request);
            if (request.BindingPartId != null && part == null) return new("WatchUnavailable");
            if (SelectedExpression(element, resolved.Id, part) is not { } expression ||
                !BindingMonitor.Accepts(expression) ||
                properties.Verify(token) != null) return new("WatchUnavailable");
            var next = new BindingMonitor(this, id, path, request.PropertyName, resolved.Id, expression, element.Dispatcher, part);
            bindingMonitor = next;
            next.Start(element, expression);
            if (next.Current() && next.Read(request) is { Status: "started" } initial) return initial;
        }
        catch (OperationCanceledException)
        {
            EndBindingMonitor();
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            EndBindingMonitor();
            return new("WatchUnavailable");
        }
        EndBindingMonitor();
        return new("StaleElement");
    }

    private static BindingExpression? SelectedExpression(FrameworkElement element, DependencyProperty dp, PartChoice? part)
    {
        var local = LocalExpression(element, dp);
        return part == null ? local as BindingExpression : part.Resolve(local);
    }

    private static BindingExpressionBase? LocalExpression(FrameworkElement element, DependencyProperty dp) =>
        DependencyPropertyHelper.GetValueSource(element, dp) is
            { BaseValueSource: BaseValueSource.Local, IsExpression: true, IsCurrent: false }
            ? element.ReadLocalValue(dp) as BindingExpressionBase : null;

    private void EndBindingMonitor()
    {
        var monitor = bindingMonitor;
        bindingMonitor = null;
        monitor?.Detach();
    }

    private sealed class BindingMonitor
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly EventInfo? Notification;
        private static readonly Func<BindingExpressionBase, bool>? Fallback;
#if NET8_0
        internal const bool SynchronousOnly = true;
#else
        internal const bool SynchronousOnly = false;
#endif

        static BindingMonitor()
        {
            try
            {
                var type = typeof(BindingExpressionBase);
#if NET8_0
                if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || Environment.Version != new Version(8, 0, 34) ||
                    type.Assembly.GetName().Version != new Version(8, 0, 0, 0) ||
                    type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                        .StartsWith("8.0.34-servicing.", StringComparison.Ordinal) != true) return;
#else
                if (type.Assembly.GetName().Version?.Major != 10) return;
#endif
                if (type.GetEvent("ValueChanged", Flags) is not
                        { AddMethod: { IsStatic: false, IsVirtual: false }, RemoveMethod: { IsStatic: false, IsVirtual: false },
                          EventHandlerType: { } handler } changed ||
                    !handler.IsGenericType || handler.GetGenericTypeDefinition() != typeof(EventHandler<>) ||
                    !typeof(EventArgs).IsAssignableFrom(handler.GenericTypeArguments[0]) ||
                    handler.GenericTypeArguments[0] != type.Assembly.GetType("MS.Internal.Data.BindingValueChangedEventArgs")) return;
#if NET8_0
                if (type.GetProperty("UsingFallbackValue", Flags)?.GetMethod is not { IsVirtual: false, IsStatic: false } reader ||
                    reader.ReturnType != typeof(bool) || reader.GetParameters().Length != 0) return;
                Fallback = reader.CreateDelegate<Func<BindingExpressionBase, bool>>();
#else
                Fallback = StoredPath.FallbackReader;
#endif
                Notification = changed;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                // Unrecognized private framework layout. Do not attach a listener.
            }
        }

        internal static bool Supported => Notification != null && Fallback != null;

        internal static bool Accepts(BindingExpression binding) => BindingHistory.Known(binding.Status.ToString()) &&
            (!SynchronousOnly || !binding.ParentBinding.IsAsync && binding.Status != BindingStatus.AsyncRequestPending);

        private readonly WindowInspection owner;
        private readonly VisualAddress path;
        private readonly string name;
        private readonly DependencyProperty property;
        private readonly PartChoice? part;
        private readonly WeakReference<BindingExpression> expression;
        private readonly string initial;
        private readonly bool initialFallback;
        private readonly Queue<BindingNotice> changes = new(WatchHistory.Capacity);
        private readonly string subscription = Guid.NewGuid().ToString("N");
        private readonly long started = Environment.TickCount64;
        private readonly DispatcherTimer timer;
        private Delegate? handler;
        private long sequence;
        private bool invalid;
        internal string Id { get; }

        internal BindingMonitor(WindowInspection owner, string id, VisualAddress path, string name,
            DependencyProperty property, BindingExpression binding, Dispatcher dispatcher, PartChoice? part)
        {
            this.owner = owner;
            this.path = path;
            this.name = name;
            this.property = property;
            this.part = part;
            Id = id;
            expression = new(binding);
            initial = binding.Status.ToString();
            initialFallback = Fallback!(binding);
            timer = new(DispatcherPriority.Normal, dispatcher)
                { Interval = TimeSpan.FromMilliseconds(WatchHistory.Lifetime) };
        }

        internal void Start(FrameworkElement element, BindingExpression binding)
        {
            EventHandler receive = Changed;
            handler = receive.Method.CreateDelegate(Notification!.EventHandlerType!, this);
            Notification.AddMethod!.Invoke(binding, [handler]);
            element.Unloaded += Unloaded;
            element.IsVisibleChanged += ChangedContext;
            path.ObserveData(ChangedContext);
            element.Dispatcher.ShutdownStarted += End;
            timer.Tick += End;
            timer.Start();
        }

        private void End(object? sender, EventArgs args)
        {
            if (owner.bindingMonitor == this) owner.EndBindingMonitor();
        }

        private void Unloaded(object sender, RoutedEventArgs args) => End(sender, args);
        private void ChangedContext(object sender, DependencyPropertyChangedEventArgs args) => End(sender, EventArgs.Empty);

        internal void Detach()
        {
            timer.Stop();
            timer.Tick -= End;
            timer.Dispatcher.ShutdownStarted -= End;
            if (path.Identity is FrameworkElement element)
            {
                element.Unloaded -= Unloaded;
                element.IsVisibleChanged -= ChangedContext;
            }
            path.ReleaseData(ChangedContext);
            if (handler != null && expression.TryGetTarget(out var binding))
                Notification!.RemoveMethod!.Invoke(binding, [handler]);
        }

        internal bool Current() => !invalid && Environment.TickCount64 - started < WatchHistory.Lifetime &&
            !path.RequiresCustomChildren() && owner.ResolveVisual(path, visible: true) is FrameworkElement { IsLoaded: true } element &&
            owner.TreeRoot(Id)?.Identity == element && expression.TryGetTarget(out var binding) &&
            ReferenceEquals(SelectedExpression(element, property, part), binding) && Accepts(binding);

        private void Changed(object? sender, EventArgs args)
        {
            long elapsed = Environment.TickCount64 - started;
            if (invalid || owner.bindingMonitor != this || elapsed >= WatchHistory.Lifetime) return;
            if (!expression.TryGetTarget(out var binding) || !ReferenceEquals(sender, binding) ||
                !Accepts(binding))
            {
                invalid = true;
                return;
            }
            if (changes.Count == WatchHistory.Capacity) changes.Dequeue();
            changes.Enqueue(new(++sequence, elapsed, binding.Status.ToString(), Fallback!(binding)));
        }

        internal BindingHistory Read(WatchRequest request)
        {
            long elapsed = Environment.TickCount64 - started;
            if (elapsed >= WatchHistory.Lifetime || !expression.TryGetTarget(out var binding) ||
                part?.Id != request.BindingPartId || name != request.PropertyName ||
                request.Action != "start" && subscription != request.SubscriptionId)
                return new("StaleSubscription");
            if (request.AfterSequence > sequence) return new("InvalidSequence");
            long missed = Math.Max(0, sequence - request.AfterSequence - WatchHistory.Capacity);
            return new(request.Action switch { "start" => "started", "stop" => "stopped", _ => "active" },
                subscription, name, initial, initialFallback, binding.Status.ToString(), Fallback!(binding),
                elapsed, sequence, missed, changes.Where(c => c.Sequence > request.AfterSequence).ToArray(),
                part?.Id, part?.Index);
        }
    }
}
