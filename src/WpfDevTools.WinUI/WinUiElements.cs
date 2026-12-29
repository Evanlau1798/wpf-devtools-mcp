using System.Runtime.CompilerServices;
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

    // Labels compare live managed projections in this session. They are never
    // accepted as element references or authorization for writes.
    private sealed class ProjectionIdentity
    {
        internal Guid Id { get; } = Guid.NewGuid();
    }

    private readonly ConditionalWeakTable<DependencyObject, ProjectionIdentity> labels = new();
    private Guid labelSession;

    private Guid ProjectionLabel(Guid session, DependencyObject projection)
    {
        if (labelSession != session)
        {
            labels.Clear();
            labelSession = session;
        }
        return labels.GetValue(projection, static _ => new()).Id;
    }

    internal Task<FrameReport?> MeasureFrames(Func<bool> connected, CancellationToken token) =>
        new WinUiFrameSampler(queue, root, current, connected).Observe(token);

    // All selection state and all visual changes belong to the window thread.
    // A delayed disconnect can only release the session that issued it.
    internal void Release(Guid? session = null, bool endRows = false)
    {
        if (!queue.HasThreadAccess)
        {
            queue.TryEnqueue(DispatcherQueuePriority.High, () => Release(session, endRows));
            return;
        }
        if (endRows && (session == null || session == rows?.Session)) rows = null;
        if (visualRow is { } row && (session == null || row.Session == session))
        {
            visualRow = null;
            row.Dispose();
        }
        if (selected is not { } active || session != null && active.Session != session) return;
        selected = null;
        active.Dispose();
    }

    internal WinUiMessage ObserveButton(WinUiMessage request, Func<bool> connected)
    {
        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        if (active.Field is not Button target || target.GetType() != typeof(Button))
            return request with { Error = "Unsupported" };

        // No hit test, automation peer, command read or input. A clear path to
        // the selected content root cannot prove that the point is uncovered.
        DependencyObject? node = target;
        int? blocked = null;
        for (int depth = 0; node != null && depth < 128; depth++)
        {
            if (node is UIElement { IsHitTestVisible: false }) blocked ??= depth;
            if (ReferenceEquals(node, root))
            {
                var facts = new PublishedButton(target.IsEnabled, target.IsHitTestVisible, blocked,
                    target.FocusState.ToString(), target.IsTabStop, target.AllowFocusOnInteraction, target.IsPressed);
                if (!connected() || !active.Current()) return stale;
                return facts.Valid() ? request with { Button = facts } : request with { Error = "Unsupported" };
            }
            node = VisualTreeHelper.GetParent(node);
        }
        return stale;
    }

    internal WinUiMessage Registrations(WinUiMessage request, Func<bool> connected)
    {
        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        var handlers = WinUiRoutedHandler.Inventory(active.Field, request.RegisteredEvent!);
        return connected() && active.Current() ? request with { HandlerEntries = handlers } : stale;
    }

    internal WinUiMessage Names(WinUiMessage request, Func<bool> connected)
    {
        var stale = request with { SdkName = null, Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        var result = WinUiNameMap.Inspect(active.Field, active.NameMap, request);
        return connected() && active.Current() && active.NameMap == WinUiNameMap.Version(active.Field) ? result : stale;
    }

    internal WinUiMessage InspectTree(WinUiMessage request, Func<bool> connected, CancellationToken token)
    {
        var reply = request with { Query = null, Tree = TreeResult.Failure("StaleElement") };
        if (request.Method == "visual" && visualRow is { } row &&
            row.Session == request.Session && row.Generation == request.Generation)
        {
            bool RowCurrent() => connected() && row.Current();
            return RowCurrent()
                ? reply with { Tree = row.Tree.Inspect(row.Row, request.Query!, RowCurrent, token) }
                : reply;
        }
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected()) return reply;
        bool visual = request.Method == "visual";
        bool Current() => connected() && (visual ? active.CurrentVisual() : active.CurrentInstance());
        if (!Current()) return reply;
        var tree = visual ? active.VisualTree : active.Tree;
        var result = tree.Inspect(active.Field, request.Query!, Current, token);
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
            Release(request.Session, endRows: true);
            return request;
        }
        if (request.Method is "selectElement" or "selectList")
        {
            Release();
            var reply = request with { SdkName = null };
            var (element, error) = Find(request.SdkName!, out var items, request.Method == "selectList");
            if (rows is { } prior && (request.Method != "selectElement" || items != null ||
                request.Session != prior.Session || prior.Data.Log.Expired || prior.Name != request.SdkName ||
                !prior.Element.TryGetTarget(out var original) || !ReferenceEquals(original, element)))
                rows = null;
            if (element == null) return reply with { Error = error };
            if (!Visible(element))
            {
                rows = null;
                return reply with { Error = "StaleElement" };
            }
            var next = new Selection(this, element, request.Session, ++generation, items);
            selected = next;
            return reply with { Generation = next.Generation };
        }

        var active = selected;
        if (request.Method is "retention" or "rowRetention")
        {
            var reply = request with { Retention = null, Cohort = new RetentionReply("StaleElement") };
            if (active == null || active.Session != request.Session || active.Generation != request.Generation ||
                connected?.Invoke() != true) return reply;
            if (active.CurrentInstance())
            {
                var result = CollectSource(request, active, connected);
                if (connected() && active.CurrentInstance()) return reply with { Cohort = result };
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
        if (active.ListOnly && active.CurrentList())
        {
            if (request.Method is "binding" or "viewModel")
            {
                if (request.Method != "binding" || !PublishedBinding.ListProperty(request.PropertyName))
                    return response with { Error = "Unsupported" };
                var facts = active.Data(root, request);
                if (active.CurrentList()) return facts;
            }
        }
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

    private sealed class Selection : IDisposable
    {
        private readonly WinUiElements owner;
        private readonly FrameworkElement element;
        internal FrameworkElement Field => element;
        private readonly string name;
        private readonly FrameworkElement? items;
        private readonly IDisposable? lease;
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
        internal readonly WinUiContentTree VisualTree = new(visualOnly: true);
        internal readonly Guid? NameMap;
        internal readonly Guid Session;
        internal readonly long Generation;

        internal Selection(WinUiElements owner, FrameworkElement element, Guid session, long generation, FrameworkElement? items)
        {
            this.owner = owner;
            this.element = element;
            this.items = items;
            rowIndex = RealizedIndex(items, element);
            name = element.Name;
            NameMap = WinUiNameMap.Version(element);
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
                if (items is ListView list)
                {
                    Watch(element, ContentControl.ContentProperty);
                    lease = new ListLease(list.Items, rowIndex, Invalidate);
                }
                else if (items is ItemsRepeater panel) lease = new RepeaterLease(panel, element, Invalidate);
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
                !owner.Visible(element))
            {
                if (ReferenceEquals(this, owner.selected)) owner.Release(endRows: true);
            }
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
        internal bool ListOnly => element is ListView or ListBox or ComboBox;
        internal bool CurrentList() => ListOnly && HasLivePath() &&
            ReferenceEquals(owner.Find(name, out _, listsOnly: true).Element, element);
        internal bool CurrentVisual() => items == null ? CurrentInstance() : CurrentForScroll();
        internal bool CurrentInstance() => !ListOnly && items == null && HasLivePath();

        private bool HasLivePath() => ReferenceEquals(this, owner.selected) &&
            Environment.TickCount64 - started < Lifetime && owner.IsCurrent() &&
            element.Name == name && context.Current() && owner.Visible(element);

        internal bool Current() => items == null && CurrentForScroll();

        internal bool CurrentForScroll() => !ListOnly && HasLivePath() &&
            (items == null || rowIndex >= 0 && RealizedIndex(items, element) == rowIndex) &&
            ReferenceEquals(owner.Find(name, out var source).Element, element) && ReferenceEquals(source, items);

        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= Expired;
            lease?.Dispose();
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
