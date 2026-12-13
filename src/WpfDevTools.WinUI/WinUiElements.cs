using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements(FrameworkElement root, Func<bool> current)
{
    private const int Lifetime = 120_000;
    private readonly DispatcherQueue queue = root.DispatcherQueue;
    private Selection? selected;
    private long generation;

    internal Task<FrameReport?> MeasureFrames(Func<bool> connected, CancellationToken token) =>
        new WinUiFrameSampler(queue, root, current, connected).Observe(token);

    // All selection state and all visual changes belong to the window thread.
    // A delayed disconnect can only release the session that issued it.
    internal void Release(Guid? session = null)
    {
        if (!queue.HasThreadAccess)
        {
            queue.TryEnqueue(DispatcherQueuePriority.High, () => Release(session));
            return;
        }
        if (selected is not { } active || session != null && active.Session != session) return;
        selected = null;
        active.Dispose();
    }

    internal WinUiMessage Logical(WinUiMessage request, Func<bool> connected, CancellationToken token)
    {
        var reply = request with { Query = null, Tree = TreeResult.Failure("StaleElement") };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.CurrentInstance()) return reply;
        var result = active.Tree.Inspect(active.Field, request.Query!,
            () => connected() && active.CurrentInstance(), token);
        return reply with { Tree = result };
    }

    internal WinUiMessage UpdateBinding(WinUiMessage request, Func<bool> connected)
    {
        var update = request.Update!;
        var reply = request with { Update = null };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !active.Current()) return reply with { Updated = update.Report("NotStarted") };
        try { return reply with { Updated = active.UpdateBinding(update, connected) }; }
        finally
        {
            if (ReferenceEquals(selected, active) && !active.Current()) Release();
        }
    }

    internal WinUiMessage ModelValue(WinUiMessage request, Func<bool> connected)
    {
        var reply = request with { ModelRead = null, Edit = null };
        var edit = request.Edit;
        WinUiMessage Failure(string readCode, string writeCode) => edit == null
            ? reply with { Reading = new(readCode) }
            : reply with { Edited = new(edit.WriteId, edit.PropertyName, writeCode) };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !active.Current()) return Failure("StaleElement", "StaleWrite");
        try
        {
            return edit == null ? reply with { Reading = active.ReadValue(request.ModelRead!, connected) }
                : reply with { Edited = active.EditValue(edit, connected) };
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return Failure("ReadInterrupted", "WriteInterrupted");
        }
        finally
        {
            if (ReferenceEquals(selected, active) && !active.Current()) Release();
        }
    }

    internal WinUiMessage Commands(WinUiMessage request, Func<bool> connected)
    {
        var response = request with { Command = null };
        var active = selected;
        if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
            !active.Current())
            return response with { CommandResult = new("StaleElement") };
        try
        {
            var result = active.InspectCommands(request.Command!, connected);
            return response with { CommandResult = result };
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return response with { CommandResult = new(request.Method == "listCommands" ?
                "CommandsUnavailable" : request.Method == "executeCommand" ? "ExecutionInterrupted" : "EvaluationInterrupted") };
        }
        finally
        {
            if (ReferenceEquals(selected, active) && !active.Current()) Release();
        }
    }

    internal WinUiMessage Inspect(WinUiMessage request, Func<bool>? connected = null)
    {
        if (request.Method == "clearElement")
        {
            Release(request.Session);
            return request;
        }
        if (request.Method == "selectElement")
        {
            Release();
            var reply = request with { SdkName = null };
            var (element, error) = Find(request.SdkName!, out var list);
            if (element == null) return reply with { Error = error };
            if (!Visible(element)) return reply with { Error = "StaleElement" };
            var next = new Selection(this, element, request.Session, ++generation, list);
            selected = next;
            return reply with { Generation = next.Generation };
        }

        var active = selected;
        if (request.Method == "retention")
        {
            var reply = request with { Retention = null, Cohort = new RetentionReply("StaleElement") };
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                connected?.Invoke() != true) return reply;
            if (active.CurrentInstance())
            {
                var result = active.Retention.Execute(request.Retention!);
                if (active.CurrentInstance()) return reply with { Cohort = result };
            }
            if (ReferenceEquals(selected, active)) Release(request.Session);
            return reply;
        }
        if (request.Method == "traceRoute")
        {
            var reply = request with { Trace = null, Route = new RouteReply("StaleElement") };
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                connected?.Invoke() != true) return reply;
            if (active.Current())
            {
                var result = active.Route.Execute(request.Trace!);
                if (active.Current()) return reply with { Route = result };
            }
            Release(request.Session);
            return reply;
        }
        if (request.Method == "watchProperty")
        {
            var reply = request with { Watch = null, History = new WatchReply("StaleElement") };
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                connected?.Invoke() != true) return reply;
            if (active.Current())
            {
                var result = active.Observer.Execute(request.Watch!);
                if (active.Current()) return reply with { History = result };
            }
            Release(request.Session);
            return reply;
        }
        var response = request with { PropertyName = null, ModelCursor = null };
        if (active == null || active.Session != request.Session || active.Generation != request.Generation)
            return response with { Error = "StaleElement" };
        if (!active.Current())
        {
            Release();
            return response with { Error = "StaleElement" };
        }
        if (request.Method is "binding" or "viewModel")
        {
            var facts = active.Data(root, request);
            if (active.Current()) return facts;
            Release();
            return response with { Error = "StaleElement" };
        }
        if (request.Method == "invalidateLayout")
        {
            if (connected?.Invoke() != true) return request with { Error = "StaleElement" };
            active.RequestLayout();
            return request with { Status = "Requested" };
        }
        if (request.Method == "geometry")
        {
            var facts = active.Measure(root);
            if (!active.Current())
            {
                Release();
                return request with { Error = "StaleElement" };
            }
            return facts == null ? request with { Error = "GeometryUnavailable" } :
                request with { Generation = null, Geometry = facts };
        }
        if (request.Duration == 0)
            return request with { Status = active.Outline.Clear() ? "Cleared" : "Inactive" };
        if (!active.Outline.Add(request.Duration!.Value))
            return request with { Error = "HighlightUnavailable" };
        if (active.Current()) return request with { Status = "Added" };
        Release();
        return request with { Error = "StaleElement" };
    }

    // Walk only realized nodes, without FindName or template expansion.
    // A partial search cannot establish uniqueness.
    private (FrameworkElement? Element, string? Error) Find(string name, out ListView? list)
    {
        list = null;
        var stack = new Stack<(DependencyObject Node, ListView? Owner)>();
        stack.Push((root, null));
        FrameworkElement? match = null;
        int remaining = 12_000;
        while (stack.TryPop(out var entry))
        {
            var (node, owner) = entry;
            remaining--;
            if (node is PasswordBox or TextBox or RichEditBox or NumberBox or AutoSuggestBox or
                ItemsRepeater or (ItemsControl and not ListView)) continue;
            // Only a realized ListViewItem itself can be selected for scrolling.
            // Never walk its data template or treat the inherited context as its row.
            if (node is ListView next)
            {
                if (owner != null) continue;
                owner = next;
            }
            if (owner != null && node is ListViewItem item)
            {
                if (item.IsLoaded && item.Name == name && owner.IndexFromContainer(item) >= 0)
                {
                    if (match != null) return (null, "AmbiguousElement");
                    match = item;
                    list = owner;
                }
                continue;
            }
            if (owner == null && node is FrameworkElement { IsLoaded: true } element && element.Name == name)
            {
                if (match != null) return (null, "AmbiguousElement");
                match = element;
            }
            int count = VisualTreeHelper.GetChildrenCount(node);
            if (count > remaining - stack.Count) return (null, "TreeLimit");
            for (int i = 0; i < count; i++) stack.Push((VisualTreeHelper.GetChild(node, i), owner));
        }
        return match == null ? (null, "FieldNotFound") : (match, null);
    }

    private bool Visible(FrameworkElement element)
    {
        if (!element.IsLoaded || !ReferenceEquals(element.XamlRoot, root.XamlRoot)) return false;
        DependencyObject? node = element;
        for (int i = 0; node != null && i < 128; i++)
        {
            if (node is UIElement ui && (ui.Visibility != Visibility.Visible || !(ui.Opacity > 0))) return false;
            if (ReferenceEquals(node, root)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private sealed class Selection : IDisposable
    {
        private readonly WinUiElements owner;
        private readonly FrameworkElement element;
        internal FrameworkElement Field => element;
        private readonly string name;
        private readonly ListView? list;
        private readonly int rowIndex;
        private readonly long started = Environment.TickCount64;
        private readonly WinUiDataContext context;
        private readonly DispatcherQueueTimer timer;
        private readonly List<(DependencyObject Node, DependencyProperty Property, long Token)> watches = [];
        internal readonly WinUiOutline Outline;
        internal readonly WinUiWatch Observer;
        internal readonly WinUiRoute Route;
        internal readonly WinUiRetention Retention;
        internal readonly WinUiContentTree Tree = new();
        internal readonly Guid Session;
        internal readonly long Generation;

        internal Selection(WinUiElements owner, FrameworkElement element, Guid session, long generation, ListView? list)
        {
            this.owner = owner;
            this.element = element;
            this.list = list;
            rowIndex = list?.IndexFromContainer(element) ?? -1;
            name = element.Name;
            Session = session;
            Generation = generation;
            Outline = new(element);
            timer = owner.queue.CreateTimer();
            context = new(owner.Root, [element], Invalidate);
            // Name uniqueness and the complete path are checked on start/read/stop.
            // During dispatch, use the exact source and the selection's invalidation
            // callbacks. Searching unrelated subtrees here can stall every route node.
            Route = new(element, owner.Root, () => ReferenceEquals(this, owner.selected) &&
                Environment.TickCount64 - started < Lifetime && element.IsLoaded && owner.IsCurrent());
            Observer = new(element, CurrentInstance);
            Retention = new(element, CurrentInstance);
            try
            {
                Watch(element, FrameworkElement.NameProperty);
                if (list != null) Watch(element, ContentControl.ContentProperty);
                for (DependencyObject? node = element; node != null; node = VisualTreeHelper.GetParent(node))
                {
                    if (node is UIElement)
                    {
                        Watch(node, UIElement.VisibilityProperty);
                        Watch(node, UIElement.OpacityProperty);
                    }
                    if (ReferenceEquals(node, owner.Root)) break;
                }
                timer.Interval = TimeSpan.FromMilliseconds(Lifetime);
                timer.IsRepeating = false;
                timer.Tick += Expired;
                timer.Start();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Watch(DependencyObject node, DependencyProperty property) =>
            watches.Add((node, property, node.RegisterPropertyChangedCallback(property, Changed)));

        private void Changed(DependencyObject node, DependencyProperty property)
        {
            if (property == FrameworkElement.NameProperty || property == ContentControl.ContentProperty ||
                !owner.Visible(element)) Invalidate();
        }

        private void Expired(DispatcherQueueTimer sender, object args) => Invalidate();

        private void Invalidate()
        {
            if (ReferenceEquals(this, owner.selected)) owner.Release();
        }

        private readonly ModelCommands commands = new();

        internal CommandReport InspectCommands(CommandQuery query, Func<bool> connected) =>
            commands.Inspect(name, element.DataContext, query, () => connected() && Current(),
                static (command, argument) => command.CanExecute(argument),
                static (command, argument) => command.Execute(argument));

        private readonly ModelPages pages = new();
        private readonly ModelValueReader reader = new();

        internal ModelEditResult EditValue(ModelEditRequest request, Func<bool> connected) =>
            reader.Edit(element.DataContext, request, () => connected() && Current());

        internal ModelReading ReadValue(ModelReadRequest request, Func<bool> connected) =>
            reader.Read(element.DataContext, request, () => connected() && Current());

        private (BindingDirections Keys, Microsoft.UI.Xaml.Data.BindingExpression Expression,
            long Started)? update;

        internal WinUiMessage Data(FrameworkElement root, WinUiMessage request)
        {
            if (request.Method == "binding") update = null;
            var result = WinUiSources.Read(element, root, request, pages, reader);
            if (element is Slider && result.Binding is { PropertyName: "Value", Kind: "Binding",
                Mode: "TwoWay", Item: "SameAsContext", SourceKind: "DataContext" } fact &&
                WinUiMessage.ValidName(fact.Path) && element.GetBindingExpression(Slider.ValueProperty) is { } expression &&
                expression.ParentBinding.UpdateSourceTrigger == Microsoft.UI.Xaml.Data.UpdateSourceTrigger.Explicit &&
                expression.DataItem != null && ReferenceEquals(element.DataContext, expression.DataItem))
            {
                var keys = BindingDirections.Create(false, true);
                update = (keys, expression, Environment.TickCount64);
                result = result with { Binding = fact with { Update = keys } };
            }
            return result;
        }

        internal BindingUpdated UpdateBinding(BindingUpdateRequest request, Func<bool> connected)
        {
            var pending = update;
            update = null;
            if (pending is not { } slot || !slot.Keys.Offers(request) || request.PropertyName != "Value")
                return request.Report("NotStarted");
            bool Live() => Current() && ReferenceEquals(element.GetBindingExpression(Slider.ValueProperty), slot.Expression) &&
                slot.Expression.DataItem != null && ReferenceEquals(element.DataContext, slot.Expression.DataItem) &&
                connected();
            string failure = "NotStarted";
            try
            {
                if (!Live() || Environment.TickCount64 - slot.Started >= 60_000) return request.Report(failure);
                failure = "Threw";
                slot.Expression.UpdateSource();
                failure = "Unknown";
                return request.Report(Live() ? "Returned" : failure);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
            {
                return request.Report(failure);
            }
        }

        internal void RequestLayout() => element.InvalidateMeasure();

        internal PublishedGeometry? Measure(FrameworkElement root) => WinUiGeometry.Read(element, root, Generation);

        // The ID identifies the selected instance. Retention never resolves another name.
        internal bool CurrentInstance() => list == null && HasLivePath();

        private bool HasLivePath() => ReferenceEquals(this, owner.selected) &&
            Environment.TickCount64 - started < Lifetime && owner.IsCurrent() &&
            element.Name == name && context.Current() && owner.Visible(element);

        internal bool Current() => list == null && CurrentForScroll();

        internal bool CurrentForScroll() => HasLivePath() &&
            (list == null || rowIndex >= 0 && list.IndexFromContainer(element) == rowIndex) &&
            ReferenceEquals(owner.Find(name, out var source).Element, element) && ReferenceEquals(source, list);

        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Expired;
            foreach (var watch in watches)
                watch.Node.UnregisterPropertyChangedCallback(watch.Property, watch.Token);
            watches.Clear();
            Route.Dispose();
            Retention.Dispose();
            Observer.Dispose();
            context.Dispose();
            Outline.Clear();
        }
    }

    private FrameworkElement Root => root;
    private bool IsCurrent() => current();
}
