using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private RetentionMonitor? retention;

    internal RetentionReply ObserveRetention(string id, RetentionRequest request, CancellationToken lifetime)
    {
        window.VerifyAccess();
        bool start = request.Action == "start";
        try
        {
            if (retention is { } old && !old.Current()) ClearRetention();
            if (!start)
            {
                if (retention is not { } active || id != active.ElementId || !active.Session.Matches(request))
                    return new("StaleObservation");
                active.Sample();
                if (!active.Current())
                {
                    ClearRetention();
                    return new("StaleObservation");
                }
                var report = active.Session.Reply(request.Action);
                if (report.Status != "active") ClearRetention();
                return report;
            }
            if (retention != null) return new("ObservationActive");
            if (RequiresCustomChildren(id) || TreeRoot(id) is not { } path ||
                ResolveVisual(path, visible: true) is not FrameworkElement { IsLoaded: true } element)
                return new("StaleElement");
            var property = request.PropertyName switch
            {
                "Width" => FrameworkElement.WidthProperty,
                "Height" => FrameworkElement.HeightProperty,
                _ => UIElement.OpacityProperty
            };
            var next = new RetentionMonitor(this, id, path, element, property, new(request), lifetime);
            if (!next.Sample()) return new("RetentionUnavailable");
            retention = next;
            next.Listen();
            var result = next.Session.Reply("start");
            if (result.Status == "started" && next.Current()) return result;
            ClearRetention();
            return new("StaleElement");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            ClearRetention();
            return new(start ? "RetentionUnavailable" : "StaleObservation");
        }
    }

    private void ClearRetention()
    {
        var prior = retention;
        retention = null;
        prior?.Detach();
    }

    private sealed class RetentionMonitor(WindowInspection owner, string id, VisualAddress address,
        FrameworkElement field, DependencyProperty property, RetentionObservation session, CancellationToken lifetime)
    {
        internal string ElementId { get; } = id;
        internal RetentionObservation Session { get; } = session;
        private readonly DispatcherTimer timer = new(DispatcherPriority.Background, field.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(RetentionRequest.Period) };

        internal bool Current() => !lifetime.IsCancellationRequested && !Session.Log.Expired &&
            owner.retention == this && field.IsLoaded && !address.RequiresCustomChildren() &&
            ReferenceEquals(owner.TreeRoot(ElementId)?.Identity, field) &&
            ReferenceEquals(owner.ResolveVisual(address, visible: true), field);

        internal bool Sample()
        {
            var state = DependencyPropertyHelper.GetValueSource(field, property);
            if (!state.IsExpression)
            {
                Session.Log.Empty();
                return false;
            }
            // Only consider an existing local Binding. Reading styles can run app trigger conditions.
            if (state.BaseValueSource != BaseValueSource.Local || state.IsCurrent ||
                !StoredBinding.TryRead(field, property, out var stored) ||
                stored is not BindingExpression { Status: BindingStatus.Active, DataItem: { } source } expression ||
                source is string or PasswordBox || source.GetType().IsValueType ||
                ReferenceEquals(source, DependencyProperty.UnsetValue))
            {
                Session.Log.Skip();
                return false;
            }
            var binding = expression.ParentBinding;
            Session.Log.Sample(source, binding, expression, ReferenceEquals(source, binding.Source));
            return true;
        }

        private void Tick(object? sender, EventArgs e)
        {
            try
            {
                if (Current())
                {
                    Sample();
                    return;
                }
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { }
            End();
        }

        private void End()
        {
            if (owner.retention == this) owner.ClearRetention();
        }

        private void Changed(object sender, DependencyPropertyChangedEventArgs e) => End();
        private void Unloaded(object sender, RoutedEventArgs e) => End();
        private void Shutdown(object? sender, EventArgs e) => End();

        internal void Listen()
        {
            field.Unloaded += Unloaded;
            field.DataContextChanged += Changed;
            field.IsVisibleChanged += Changed;
            field.Dispatcher.ShutdownStarted += Shutdown;
            timer.Tick += Tick;
            timer.Start();
        }

        internal void Detach()
        {
            timer.Stop();
            timer.Tick -= Tick;
            field.Dispatcher.ShutdownStarted -= Shutdown;
            field.IsVisibleChanged -= Changed;
            field.DataContextChanged -= Changed;
            field.Unloaded -= Unloaded;
        }
    }
}
