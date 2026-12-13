using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed class WinUiWatch(FrameworkElement element, Func<bool> sameTarget) : IDisposable
{
    private WatchHistory? history;
    private DependencyProperty? property;
    private long key;
    private DispatcherQueueTimer? timer;

    internal WatchReply Execute(WatchRequest request)
    {
        if (history?.Expired == true) Dispose();
        if (request.Action != "start")
        {
            if (history == null) return new("StaleSubscription");
            var result = history.Read(request);
            if (result.Status == "stopped") Dispose();
            return result;
        }
        if (history != null) return new("WatchActive");
        var dp = request.PropertyName switch
        {
            "Width" => FrameworkElement.WidthProperty,
            "Height" => FrameworkElement.HeightProperty,
            "MinWidth" => FrameworkElement.MinWidthProperty,
            "MinHeight" => FrameworkElement.MinHeightProperty,
            "MaxWidth" => FrameworkElement.MaxWidthProperty,
            "MaxHeight" => FrameworkElement.MaxHeightProperty,
            "Opacity" => UIElement.OpacityProperty,
            _ => null
        };
        if (dp == null || element.GetValue(dp) is not double value || !request.Accepts(value))
            return new("WatchUnavailable");
        timer = element.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(WatchHistory.Lifetime);
        timer.IsRepeating = false;
        timer.Tick += Expired;
        key = element.RegisterPropertyChangedCallback(dp, Changed);
        property = dp;
        history = new(request, value);
        timer.Start();
        return history.Started();
    }

    private void Changed(DependencyObject node, DependencyProperty dp)
    {
        if (history is not { } active || dp != property) return;
        try
        {
            if (sameTarget() && node.GetValue(dp) is double value && active.Record(value)) return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Stop observing if XAML is tearing down the selected instance.
        }
        Dispose();
    }

    private void Expired(DispatcherQueueTimer sender, object args)
    {
        if (ReferenceEquals(timer, sender)) Dispose();
    }

    public void Dispose()
    {
        history = null;
        if (timer != null)
        {
            timer.Stop();
            timer.Tick -= Expired;
            timer = null;
        }
        if (property == null) return;
        var previous = property;
        property = null;
        element.UnregisterPropertyChangedCallback(previous, key);
    }
}
