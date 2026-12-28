using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    // WPF has no public enumeration of registrations. Do not build an EventRoute:
    // it can call application overrides and would conflate this node with its ancestors.
    private const BindingFlags EventFields = BindingFlags.NonPublic | BindingFlags.Public |
        BindingFlags.Instance | BindingFlags.Static;

    private sealed class HandlerLimitException : Exception;

    // Keep registration lookup and any class snapshot under the same registry lock.
    private static string? FindEvent(string name, string? owner, string unavailable,
        out RoutedEvent selected, Action<Type, RoutedEvent>? snapshot = null)
    {
        selected = null!;
        var core = typeof(EventManager).Assembly;
        var manager = core.GetType("System.Windows.GlobalEventManager");
#if NET8_0
        // WpfInspectionHost checks the self-contained 8.0.34 runtime before loading us.
        if (core.GetName().Version?.Major != 8 || Framework.Assembly.GetName().Version?.Major != 8 ||
            manager?.GetField("Synchronized", EventFields)?.GetValue(null) is not object gate ||
            gate.GetType() != typeof(object) || !Monitor.TryEnter(gate)) return unavailable;
#else
        if (core.GetName().Version?.Major != 10 || Framework.Assembly.GetName().Version?.Major != 10 ||
            manager?.GetField("Synchronized", EventFields)?.GetValue(null) is not Lock gate ||
            !gate.TryEnter()) return unavailable;
#endif
        try
        {
            var matches = EventManager.GetRoutedEvents().Where(e => e.Name == name &&
                (owner == null || e.OwnerType.FullName == owner)).Take(2).ToArray();
            if (matches.Length != 1) return matches.Length == 0 ? "UnknownEvent" : "AmbiguousEvent";
            selected = matches[0];
            if (!RoutedQuery.Label(selected.OwnerType.FullName)) return unavailable;
            snapshot?.Invoke(manager, selected);
            return null;
        }
        catch (HandlerLimitException) { return "HandlerLimit"; }
#if NET8_0
        finally { Monitor.Exit(gate); }
#else
        finally { gate.Exit(); }
#endif
    }

    private static RoutedReport ReadHandlers(FrameworkElement element, RoutedQuery request,
        CancellationToken cancellation, out RoutedEvent? signal)
    {
        signal = null;
        var groups = new List<(string Owner, Array Entries)>();
        bool classKnown = true;
        var error = FindEvent(request.EventName, request.OwnerType, "EventsUnavailable",
            out var selected, (manager, registered) =>
            {
                try { ReadClassGroups(manager, element.DependencyObjectType, registered, groups); }
                catch (Exception e) when (MissingRegistration(e)) { classKnown = false; }
            });
        if (error != null) return new(error);

        var rows = new List<RoutedRegistration>();
        var unavailable = new List<string>();
        int registration = 0;
        try
        {
            Layer("class", () =>
            {
                if (!classKnown) throw new InvalidOperationException();
                foreach (var group in groups) Add("class", group.Owner, group.Entries);
            });
            Layer("instance", () => Store("instance", element, typeof(UIElement)));
            Layer("style", () =>
            {
                if (StyleCache?.FieldType != typeof(Style)) throw new InvalidOperationException();
                if (StyleCache.GetValue(element) is Style style) Store("style", style, typeof(Style));
            });
            Layer("template", () =>
            {
                if (ActiveTemplate(element) is { } template) Store("template", template, typeof(FrameworkTemplate));
            });
            Layer("parentTemplate", () =>
            {
                if (element.TemplatedParent == null) return;
                if (element.TemplatedParent is not FrameworkElement parent ||
                    ActiveTemplate(parent) is not { } template ||
                    Framework.GetProperty("TemplateChildIndex", EventFields)!.GetValue(element) is not int index ||
                    index < 0) throw new InvalidOperationException();
                var table = typeof(FrameworkTemplate).GetField("EventDependents", EventFields)!.GetValue(template);
                if (table == null) return;
                var helper = Framework.Assembly.GetType("System.Windows.StyleHelper", true)!;
                var method = helper.GetMethod("GetChildRoutedEventHandlers", EventFields)!;
                if (method.Invoke(null, [index, selected, table]) is { } list) Add("parentTemplate", null, (Array)list);
            });
        }
        catch (HandlerLimitException) { return new("HandlerLimit"); }
        signal = selected;
        return new("Observed", selected.Name, selected.OwnerType.FullName, selected.RoutingStrategy.ToString(),
            rows.ToArray(), unavailable.ToArray());

        void Layer(string name, Action read)
        {
            cancellation.ThrowIfCancellationRequested();
            int count = rows.Count, previous = registration;
            try { read(); }
            catch (Exception error) when (MissingRegistration(error))
            {
                rows.RemoveRange(count, rows.Count - count);
                registration = previous;
                unavailable.Add(name);
            }
        }

        void Store(string source, object node, Type owner)
        {
            var store = owner.GetProperty("EventHandlersStore", EventFields)!.GetValue(node);
            if (store == null) return;
            var type = store.GetType();
            var list = type.GetProperty("Item", EventFields, null, null, [typeof(RoutedEvent)], null)!
                .GetValue(store, [selected]);
            if (list == null) return;
            int count = (int)list.GetType().GetProperty("Count", EventFields)!.GetValue(list)!;
            if (count > RoutedReport.Limit - rows.Count) throw new HandlerLimitException();
            if (count == 0) return;
            var array = (Array)type.GetMethod("GetRoutedEventHandlers", EventFields)!.Invoke(store, [selected])!;
            if (array.Length != count) throw new InvalidOperationException();
            Add(source, null, array);
        }

        void Add(string source, string? owner, Array items)
        {
            if (items.Length > RoutedReport.Limit - rows.Count) throw new HandlerLimitException();
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                var t = item.GetType();
                var handler = (Delegate)t.GetProperty("Handler", EventFields)!.GetValue(item)!;
                bool handled = (bool)t.GetProperty("InvokeHandledEventsToo", EventFields)!.GetValue(item)!;
                int index = 0;
                registration++;
#if NET8_0
                foreach (var callback in handler.GetInvocationList())
#else
                foreach (var callback in Delegate.EnumerateInvocationList(handler))
#endif
                {
                    if (rows.Count >= RoutedReport.Limit) throw new HandlerLimitException();
                    var method = callback.Method;
                    var type = method.DeclaringType?.FullName;
                    if (!RoutedQuery.Label(type) || !RoutedQuery.Label(method.Name))
                        throw new InvalidOperationException();
                    rows.Add(new(source, owner, type!, method.Name, handled, registration, ++index));
                }
            }
        }
    }

    private static FrameworkTemplate? ActiveTemplate(FrameworkElement element)
    {
        if (element is Control control)
        {
            if (TemplateCache?.FieldType != typeof(ControlTemplate)) throw new InvalidOperationException();
            return (ControlTemplate?)TemplateCache.GetValue(control);
        }
        if (element is ContentPresenter or ItemsPresenter) throw new InvalidOperationException();
        var getter = element.GetType().GetProperty("TemplateInternal", AppearanceFields)?.GetMethod;
        if (getter == null || getter.DeclaringType != Framework) throw new InvalidOperationException();
        return null;
    }

    private static bool MissingRegistration(Exception error) =>
        error is not (OutOfMemoryException or AccessViolationException or OperationCanceledException or HandlerLimitException);

    // Read self registrations only. Asking WPF for the effective handler chain populates
    // inherited caches and can return the same base registration more than once.
    private static void ReadClassGroups(Type manager, DependencyObjectType selected, RoutedEvent signal,
        List<(string Owner, Array Entries)> rows)
    {
        var table = manager.GetField("_dTypedClassListeners", EventFields)!.GetValue(null)!;
        var item = table.GetType().GetProperty("Item", EventFields)!;
        int remaining = RoutedReport.Limit;
        for (var key = selected; key != null; key = key.BaseType)
        {
            var store = item.GetValue(table, [key]);
            if (store == null) continue;
            var type = store.GetType();
            int index = (int)type.GetMethod("GetHandlersIndex", EventFields)!.Invoke(store, [signal])!;
            if (index < 0) continue;
            var list = type.GetField("_eventHandlersList", EventFields)!.GetValue(store)!;
            var array = (Array)list.GetType().GetField("List", EventFields)!.GetValue(list)!;
            var slot = array.GetValue(index)!;
            if (!(bool)slot.GetType().GetField("HasSelfHandlers", EventFields)!.GetValue(slot)!) continue;
            var existing = type.GetMethod("GetExistingHandlers", EventFields)!.Invoke(store, [index])!;
            var handlers = (Array)existing.GetType().GetField("Handlers", EventFields)!.GetValue(existing)!;
            if (handlers.Length > remaining) throw new HandlerLimitException();
            remaining -= handlers.Length;
            if (!RoutedQuery.Label(key.SystemType.FullName)) throw new InvalidOperationException();
            rows.Add((key.SystemType.FullName!, (Array)handlers.Clone()));
        }
    }
}
