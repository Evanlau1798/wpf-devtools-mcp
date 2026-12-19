using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed class WinUiRetention(FrameworkElement field, Func<bool> current) : IDisposable
{
    private DispatcherQueueTimer? timer;
    private RetentionObservation? session;
    private DependencyProperty? property;

    internal bool Active => session != null && !session.Log.Expired;

    internal static DependencyProperty Property(RetentionRequest request) => request.PropertyName switch
    {
        "Width" => FrameworkElement.WidthProperty,
        "Height" => FrameworkElement.HeightProperty,
        _ => UIElement.OpacityProperty
    };

    internal RetentionReply Execute(RetentionRequest request)
    {
        bool start = request.Action == "start";
        try
        {
            if (session?.Log.Expired == true) Dispose();
            if (start)
            {
                if (session != null) return new("ObservationActive");
                property = Property(request);
                var next = new RetentionObservation(request);
                if (!Sample(next))
                {
                    Dispose();
                    return new("RetentionUnavailable");
                }
                session = next;
                timer = field.DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(RetentionRequest.Period);
                timer.IsRepeating = true;
                timer.Tick += Tick;
                timer.Start();
            }
            else
            {
                if (session is not { } active || !active.Matches(request))
                    return new("StaleObservation");
                Sample(active);
            }
            if (session == null || !current())
            {
                Dispose();
                return new("StaleElement");
            }
            var result = session.Reply(request.Action);
            if (result.Status is not ("active" or "started")) Dispose();
            return result;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            Dispose();
            return new(start ? "RetentionUnavailable" : "StaleObservation");
        }
    }

    private bool Sample(RetentionObservation active) => Sample(field, property!, active);

    internal static bool Sample(FrameworkElement field, DependencyProperty property, RetentionObservation active)
    {
        var expression = field.GetBindingExpression(property);
        if (expression == null)
        {
            active.Log.Empty();
            return false;
        }
        var binding = expression.ParentBinding;
        if (binding == null || expression.DataItem is not { } source || source is string or PasswordBox ||
            source.GetType().IsValueType || ReferenceEquals(source, DependencyProperty.UnsetValue))
        {
            active.Log.Skip();
            return false;
        }
        active.Log.Sample(source, binding, expression, ReferenceEquals(source, binding.Source));
        return true;
    }

    private void Tick(DispatcherQueueTimer sender, object args)
    {
        if (sender != timer) return;
        try
        {
            if (session is { } active && !active.Log.Expired && current())
            {
                Sample(active);
                return;
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException)) { }
        Dispose();
    }

    public void Dispose()
    {
        session = null;
        property = null;
        if (timer == null) return;
        timer.Stop();
        timer.Tick -= Tick;
        timer = null;
    }
}
