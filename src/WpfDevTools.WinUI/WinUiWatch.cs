using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed class WinUiWatch(FrameworkElement element, Func<bool, bool> sameTarget, Action invalidateVisibility,
    Action<bool> observeVisibilityContext) : IDisposable
{
    private WatchHistory? history;
    private DependencyProperty? property;
    private long key;
    private DispatcherQueueTimer? timer;
    internal bool IsVisibility => property == UIElement.VisibilityProperty;

    internal WatchReply Execute(WatchRequest request)
    {
        if (history?.Expired == true) Invalidate();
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
            "Visibility" => UIElement.VisibilityProperty,
            "IsEnabled" when element is Microsoft.UI.Xaml.Controls.Control => Microsoft.UI.Xaml.Controls.Control.IsEnabledProperty,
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
        if (dp == null || !request.TryRead(ValueOf(element, dp), out var value))
            return new("WatchUnavailable");
        timer = element.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(WatchHistory.Lifetime);
        timer.IsRepeating = false;
        timer.Tick += Expired;
        try
        {
            key = element.RegisterPropertyChangedCallback(dp, Changed);
            property = dp;
            if (IsVisibility) observeVisibilityContext(true);
            history = new(request, value);
            timer.Start();
            return history.Started();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Dispose();
            return new("WatchUnavailable");
        }
    }

    private static object? ValueOf(DependencyObject element, DependencyProperty dp)
    {
        var value = element.GetValue(dp);
        if (dp != UIElement.VisibilityProperty) return value;
        return value switch
        {
            Visibility.Visible => "Visible",
            Visibility.Collapsed => "Collapsed",
            _ => null
        };
    }

    private void Changed(DependencyObject node, DependencyProperty dp)
    {
        if (history is not { } active || dp != property) return;
        try
        {
            if (sameTarget(IsVisibility) && active.Record(ValueOf(node, dp))) return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Stop observing if XAML is tearing down the selected instance.
        }
        Invalidate();
    }

    private void Invalidate()
    {
        bool visibility = IsVisibility;
        Dispose();
        if (visibility) invalidateVisibility();
    }

    private void Expired(DispatcherQueueTimer sender, object args)
    {
        if (ReferenceEquals(timer, sender)) Invalidate();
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
        if (previous == UIElement.VisibilityProperty) observeVisibilityContext(false);
    }
}
