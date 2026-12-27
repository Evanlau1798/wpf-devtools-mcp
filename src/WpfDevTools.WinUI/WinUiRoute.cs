using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed class WinUiRoute(FrameworkElement field, FrameworkElement root, Func<bool> current) : IDisposable
{
    private readonly Dictionary<UIElement, int> nodes = new(ReferenceEqualityComparer.Instance);
    private DispatcherQueueTimer? timer;
    private RouteLog? log;
    private RoutedEvent? signal;
    private object? callback;

    internal static RoutedEvent Signal(string eventName) => eventName switch
    {
        "GettingFocus" => UIElement.GettingFocusEvent,
        "LosingFocus" => UIElement.LosingFocusEvent,
        "Tapped" => UIElement.TappedEvent,
        "BringIntoViewRequested" => UIElement.BringIntoViewRequestedEvent,
        "KeyDown" => UIElement.KeyDownEvent,
        "KeyUp" => UIElement.KeyUpEvent,
        "PreviewKeyDown" => UIElement.PreviewKeyDownEvent,
        "PreviewKeyUp" => UIElement.PreviewKeyUpEvent,
        _ => throw new InvalidOperationException()
    };

    internal RouteReply Execute(RouteRequest request)
    {
        if (log?.Expired == true) Dispose();
        if (request.Action != "start")
        {
            if (log == null) return new("StaleSubscription");
            var result = log.Read(request);
            if (result.Status == "stopped") Dispose();
            return result;
        }
        if (log != null) return new("TraceActive");
        if (!request.SupportedBySdk()) return new("UnknownEvent");
        try
        {
            signal = Signal(request.EventName);
            callback = request.EventName switch
            {
                "GettingFocus" => new TypedEventHandler<UIElement, GettingFocusEventArgs>(
                    (sender, e) => Visit(sender, e.OriginalSource, e.Handled, e.Cancel)),
                "LosingFocus" => new TypedEventHandler<UIElement, LosingFocusEventArgs>(
                    (sender, e) => Visit(sender, e.OriginalSource, e.Handled, e.Cancel)),
                "Tapped" => new TappedEventHandler((sender, e) => Visit(sender, e.OriginalSource, e.Handled)),
                "BringIntoViewRequested" => new TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs>(
                    (sender, e) => Visit(sender, e.OriginalSource, e.Handled)),
                _ => new KeyEventHandler((sender, e) => Visit(sender, e.OriginalSource, e.Handled))
            };
            int distance = 0;
            for (DependencyObject? item = field; item != null; item = VisualTreeHelper.GetParent(item), distance++)
            {
                if (distance >= 128) throw new InvalidOperationException();
                if (item is UIElement target)
                {
                    target.AddHandler(signal, callback, true);
                    nodes.Add(target, distance);
                }
                if (ReferenceEquals(item, root)) break;
            }
            if (!nodes.ContainsKey(root)) throw new InvalidOperationException();
            timer = field.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(RouteLog.Lifetime);
            timer.IsRepeating = false;
            timer.Tick += Expired;
            timer.Start();
            log = new(request, "Microsoft.UI.Xaml.UIElement",
                request.EventName.StartsWith("Preview", StringComparison.Ordinal) ? "Tunnel" : "Bubble");
            return log.Started();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            Dispose();
            return new("TraceUnavailable");
        }
    }

    private void Visit(object sender, object? source, bool handled, bool? cancel = null)
    {
        if (log is not { } active || !ReferenceEquals(source, field) ||
            sender is not UIElement node || !nodes.TryGetValue(node, out var distance)) return;
        try
        {
            if (!active.Expired && current())
            {
                active.Record(distance, handled, cancel);
                return;
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException)) { }
        Dispose();
    }

    private void Expired(DispatcherQueueTimer sender, object args)
    {
        if (ReferenceEquals(sender, timer)) Dispose();
    }

    public void Dispose()
    {
        log = null;
        if (timer != null)
        {
            timer.Stop();
            timer.Tick -= Expired;
            timer = null;
        }
        if (callback != null && signal != null)
            foreach (var item in nodes.Keys) item.RemoveHandler(signal, callback);
        nodes.Clear();
        signal = null;
        callback = null;
    }
}
