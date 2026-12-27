using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private readonly ModelCommands modelCommands = new();
    private DataContextWatch? commandWatch;

    internal CommandReport InspectCommands(string id, CommandQuery request, Func<bool> peer, CancellationToken token)
    {
        window.VerifyAccess();
        bool execute = request.ExecutionId != null;
        bool listing = !execute && request.EvaluationId == null;
        if (listing) ClearCommandWatch();
        try
        {
            if (RequiresCustomChildren(id) || TreeRoot(id) is not { } address ||
                ResolveVisual(address, visible: true) is not FrameworkElement field)
                return new("StaleElement");
            var model = field.DataContext;
            if (listing) commandWatch = new(field);
            var watch = commandWatch;
            if (watch == null) return new(execute ? "StaleExecution" : "StaleEvaluation");
            bool Current() => !token.IsCancellationRequested && peer() && watch.Matches(field) &&
                TreeRoot(id) is { } current && ReferenceEquals(ResolveVisual(current, visible: true), field) &&
                ReferenceEquals(field.DataContext, model) && watch.Matches(field);
#if NET8_0
            if (!request.Valid("listCommands") || !Current()) return new("StaleElement");
            var result = modelCommands.List(id, model, request, declarationsOnly: true);
#else
            var result = modelCommands.Inspect(id, model, request, Current,
                (command, argument) => QueryCommand(field, command, argument),
                (command, argument) =>
                {
                    if (command is RoutedCommand routed) routed.Execute(argument, field);
                    else command.Execute(argument);
                });
#endif
            // Execute can itself navigate or change DataContext. Preserve the observed call outcome.
            if (result.Error != null || execute) return result;
            if (!Current()) return new(listing ? "StaleElement" : "EvaluationInterrupted");
            if (result.EvaluationId == null) ClearCommandWatch();
            return result;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            ClearCommandWatch();
            return new(listing ? "CommandsUnavailable" : execute ? "ExecutionInterrupted" : "EvaluationInterrupted");
        }
        finally
        {
#if NET8_0
            ClearCommandWatch();
#else
            if (!listing) ClearCommandWatch();
#endif
        }
    }

    // ICommand's implicit WPF route would start at the keyboard focus, possibly in another window.
    internal static bool QueryCommand(IInputElement target, ICommand command, object? argument) =>
        command is RoutedCommand routed ? routed.CanExecute(argument, target) : command.CanExecute(argument);

    internal void EndCommands()
    {
        void Clear()
        {
            ClearCommandWatch();
            ClearModelRead();
            ForgetBindingUpdate();
            ForgetBindingParts();
            ForgetLocalSelection();
            ClearDispatch();
            ClearRoute();
            ClearRetention();
            rowObservation = null;
        }
        if (window.Dispatcher.CheckAccess()) Clear();
        else if (!window.Dispatcher.HasShutdownStarted)
            _ = window.Dispatcher.InvokeAsync(Clear, DispatcherPriority.Send);
    }

    private void ClearCommandWatch()
    {
        commandWatch?.Dispose();
        commandWatch = null;
    }

    // A final reference comparison alone would miss a row that changed and came back.
    private sealed class DataContextWatch : IDisposable
    {
        private readonly WeakReference<FrameworkElement> field;
        private bool invalid;
        private readonly Action? invalidated;

        internal DataContextWatch(FrameworkElement source, Action? invalidated = null)
        {
            this.invalidated = invalidated;
            field = new(source);
            source.DataContextChanged += Changed;
            source.Unloaded += Unloaded;
        }

        internal bool Matches(FrameworkElement target) =>
            !invalid && field.TryGetTarget(out var source) && ReferenceEquals(source, target);

        private void Changed(object sender, DependencyPropertyChangedEventArgs args) => Invalidate();
        private void Unloaded(object sender, RoutedEventArgs args) => Invalidate();

        private void Invalidate()
        {
            if (invalid) return;
            invalid = true;
            invalidated?.Invoke();
        }

        public void Dispose()
        {
            invalid = true;
            if (!field.TryGetTarget(out var source)) return;
            source.DataContextChanged -= Changed;
            source.Unloaded -= Unloaded;
        }
    }
}
