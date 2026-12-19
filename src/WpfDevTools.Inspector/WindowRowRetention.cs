using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    // Never follow the next DataContext automatically. Each request must independently
    // resolve a live visual on this window. Keep neither the field nor its data alive.
    private sealed record RowObservation(WeakReference<FrameworkElement> Field, RetentionObservation Session);
    private RowObservation? rowObservation;

    private bool RowsActive()
    {
        if (rowObservation != null && (rowObservation.Session.Log.Expired ||
            !rowObservation.Field.TryGetTarget(out _))) rowObservation = null;
        return rowObservation != null;
    }

    internal RetentionReply SampleRows(string id, RetentionRequest request, CancellationToken lifetime)
    {
        window.VerifyAccess();
        bool start = request.Action == "start";
        try
        {
            if (lifetime.IsCancellationRequested) return new("StaleElement");
            if (retention is { } old && !old.Current()) ClearRetention();
            if ((RowsActive() || retention != null) && start) return new("ObservationActive");
            var prior = rowObservation;
            if (!start && prior?.Session.Matches(request) != true)
                return new("StaleObservation");
            if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
                ResolveVisual(path, visible: true) is not FrameworkElement { IsLoaded: true } field)
                return new("StaleElement");
            if (prior != null && (!prior.Field.TryGetTarget(out var original) ||
                !ReferenceEquals(field, original))) return new("StaleObservation");

            var session = prior?.Session ?? new RetentionObservation(request);
            bool sampled = SampleSource(field, RetentionProperty(request), session);
            if (start && !sampled) return new("RetentionUnavailable");
            if (lifetime.IsCancellationRequested || !ReferenceEquals(ResolveVisual(path, visible: true), field))
            {
                rowObservation = null;
                return new("StaleElement");
            }
            var reply = session.Reply(request.Action);
            if (reply.Status == "started") rowObservation = new(new(field), session);
            else if (reply.Status != "active") rowObservation = null;
            return reply;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            rowObservation = null;
            return new(start ? "RetentionUnavailable" : "StaleObservation");
        }
    }

    private static DependencyProperty RetentionProperty(RetentionRequest request) => request.PropertyName switch
    {
        "Width" => FrameworkElement.WidthProperty,
        "Height" => FrameworkElement.HeightProperty,
        _ => UIElement.OpacityProperty
    };

    private static bool SampleSource(FrameworkElement field, DependencyProperty property, RetentionObservation session)
    {
        var state = DependencyPropertyHelper.GetValueSource(field, property);
        if (!state.IsExpression)
        {
            session.Log.Empty();
            return false;
        }
        // Only consider an existing local Binding. Reading styles can run app trigger conditions.
        if (state.BaseValueSource != BaseValueSource.Local || state.IsCurrent ||
            !StoredBinding.TryRead(field, property, out var stored) ||
            stored is not BindingExpression { Status: BindingStatus.Active, DataItem: { } source } expression ||
            source is string or PasswordBox || source.GetType().IsValueType ||
            ReferenceEquals(source, DependencyProperty.UnsetValue))
        {
            session.Log.Skip();
            return false;
        }
        var binding = expression.ParentBinding;
        session.Log.Sample(source, binding, expression, ReferenceEquals(source, binding.Source));
        return true;
    }
}
