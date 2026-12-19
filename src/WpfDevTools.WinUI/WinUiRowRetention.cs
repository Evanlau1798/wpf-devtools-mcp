using Microsoft.UI.Xaml;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    // Only the weak cohort, never the selection or a timer, survives a DataContext change.
    private sealed record RowObservation(Guid Session, string Name,
        WeakReference<FrameworkElement> Element, RetentionObservation Data);
    private RowObservation? rows;

    private RetentionReply CollectSource(WinUiMessage message, Selection active, Func<bool> connected)
    {
        var request = message.Retention!;
        bool start = request.Action == "start";
        bool timed = message.Method == "retention";
        if (rows != null && (rows.Session != active.Session || rows.Data.Log.Expired ||
            !rows.Element.TryGetTarget(out _))) rows = null;

        if (start && rows != null) return new("ObservationActive");
        if (timed) return active.Retention.Execute(request);
        if (start && active.Retention.Active) return new("ObservationActive");
        var prior = rows;
        if (!start && (prior == null || !prior.Data.Matches(request) ||
            !prior.Element.TryGetTarget(out var field) || !ReferenceEquals(field, active.Field)))
            return new("StaleObservation");

        try
        {
            var session = prior?.Data ?? new RetentionObservation(request);
            bool sampled = WinUiRetention.Sample(active.Field, WinUiRetention.Property(request), session);
            if (!connected() || !active.CurrentInstance())
            {
                rows = null;
                return new("StaleElement");
            }
            if (start && !sampled) return new("RetentionUnavailable");
            var result = session.Reply(request.Action);
            if (result.Status == "started") rows = new(active.Session, active.Field.Name, new(active.Field), session);
            else if (result.Status != "active") rows = null;
            return result;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            rows = null;
            return new(start ? "RetentionUnavailable" : "StaleObservation");
        }
    }
}
