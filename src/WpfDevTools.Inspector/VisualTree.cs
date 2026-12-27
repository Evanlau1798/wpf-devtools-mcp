using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private readonly VisualPages<VisualAddress> tree = new();

    // Keep a shared path through the visual tree, never the control or its data item.
    private sealed class VisualAddress
    {
        private readonly WeakReference<DependencyObject> instance;
        private readonly WeakReference<object>? context;
        internal VisualAddress? Parent { get; }
        internal DependencyObject? Identity => instance.TryGetTarget(out var node) ? node : null;
        private int Slot { get; }
        internal bool Protected { get; }
        internal string? Name { get; }

        internal VisualAddress(DependencyObject node, VisualAddress? parent, int slot)
        {
            instance = new(node);
            Parent = parent;
            Slot = slot;
            Protected = node is PasswordBox || parent?.Protected == true;
            if (!Protected && node is FrameworkElement element)
            {
                Name = NameOf(element);
                if (element.DataContext is object row) context = new(row);
            }
        }

        // Inspect only the stored weak path before a logical query rechecks child slots.
        internal bool RequiresCustomChildren()
        {
            for (var parent = Parent; parent != null; parent = parent.Parent)
                if (parent.instance.TryGetTarget(out var node) && SkipChildren(node, true) != null) return true;
            return false;
        }

        // A local DataContext can mask an ancestor changing and changing back between reads.
        internal void ObserveData(DependencyPropertyChangedEventHandler handler)
        {
            for (var step = this; step != null; step = step.Parent)
                if (step.Identity is FrameworkElement node) node.DataContextChanged += handler;
        }

        internal void ReleaseData(DependencyPropertyChangedEventHandler handler)
        {
            for (var step = this; step != null; step = step.Parent)
                if (step.Identity is FrameworkElement node) node.DataContextChanged -= handler;
        }

        internal DependencyObject? Current()
        {
            if (!instance.TryGetTarget(out var node)) return null;
            if (Parent != null && (!Parent.instance.TryGetTarget(out var parent) ||
                Slot >= VisualTreeHelper.GetChildrenCount(parent) ||
                !ReferenceEquals(node, VisualTreeHelper.GetChild(parent, Slot)))) return null;
            if (!Protected && node is FrameworkElement element)
            {
                if (NameOf(element) != Name) return null;
                var data = element.DataContext;
                if (context == null ? data != null : !context.TryGetTarget(out var old) ||
                    !ReferenceEquals(old, data)) return null;
            }
            return node;
        }
    }

    internal TreeResult VisualTree(string? elementId, TreeQuery query, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            token.ThrowIfCancellationRequested();
            if (!query.Valid(elementId)) return TreeResult.Failure("InvalidTreeQuery");
            if (query.Cursor != null)
            {
                if (!tree.CanResume(query.Cursor)) return TreeResult.Failure("StaleCursor");
                if (!Unchanged(tree.Entries, token)) return tree.Changed();
                return tree.Next(tree.Entries.Count);
            }

            ClearHighlight();
            ClearObservations();
            ClearDispatch();
            ClearRoute();
            ClearRetention();
            ClearLogicalTree();
            var root = TreeRoot(elementId);
            if (root == null || ResolveVisual(root) is not { } node)
            {
                if (elementId != null) tree.Forget(elementId);
                return TreeResult.Failure(elementId == null ? "StaleTarget" : "StaleElement");
            }
            var entries = new List<TreeEntry<VisualAddress>>();
            var pending = new Stack<(DependencyObject Node, VisualAddress Address, int? Parent, int Depth)>();
            pending.Push((node, root, null, 0));
            while (pending.TryPop(out var item))
            {
                token.ThrowIfCancellationRequested();
                var count = VisualTreeHelper.GetChildrenCount(item.Node);
                if (count < 0) return TreeResult.Failure("TreeUnavailable");
                int index = entries.Count;
                entries.Add(new(item.Parent, item.Depth, item.Node.GetType().Name, item.Address.Name,
                    count, item.Address, !item.Address.Protected));
                if (item.Depth == query.Depth) continue;
                if (count > VisualTally.Limit - pending.Count - entries.Count)
                    return TreeResult.Failure("TreeLimit");
                for (int i = count - 1; i >= 0; i--)
                {
                    token.ThrowIfCancellationRequested();
                    var child = VisualTreeHelper.GetChild(item.Node, i);
                    pending.Push((child, new(child, item.Address, i), index, item.Depth + 1));
                }
            }
            if (!Unchanged(entries, token)) return tree.Changed();
            return tree.Start(query, elementId == null ? "wpf-window" : "element", entries, entries.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            tree.Clear();
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            tree.Clear();
            return TreeResult.Failure("TreeUnavailable");
        }
    }

    private VisualAddress? TreeRoot(string? id)
    {
        if (id == null) return new(window, null, 0);
        if (tree.Find(id) is { } root) return root;
        if (!selections.TryGetValue(id, out var selected) || Resolve(selected) is not { } node ||
            selected.Binding is { } binding && (binding.MetadataOnly || !binding.IsCurrent(node))) return null;
        var current = new VisualAddress(window, null, 0);
        foreach (var step in selected.Path)
        {
            if (!step.Instance.TryGetTarget(out var child)) return null;
            current = new(child, current, step.Index);
        }
        return current;
    }

    private bool Unchanged(IReadOnlyList<TreeEntry<VisualAddress>> entries, CancellationToken token)
    {
        if (ResolveVisual(entries[0].Anchor) == null) return false;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Anchor.Current() is not { } node ||
                VisualTreeHelper.GetChildrenCount(node) != entry.Children) return false;
        }
        return true;
    }

    private DependencyObject? ResolveVisual(VisualAddress anchor, bool visible = false)
    {
        if (anchor.Protected || !Available(window) || PresentationSource.FromVisual(window)?.RootVisual != window)
            return null;
        DependencyObject? selected = null;
        for (var step = anchor; step != null; step = step.Parent)
        {
            if (step.Current() is not { } node || visible && !Available(node)) return null;
            if (step.Parent == null && !ReferenceEquals(node, window)) return null;
            selected ??= node;
        }
        return selected;
    }

    private EnabledObservation InspectVisualButton(string id, VisualAddress anchor, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (ResolveVisual(anchor, visible: true) is ButtonBase button)
            {
                var report = ButtonInspection.Read(window, button);
                token.ThrowIfCancellationRequested();
                if (ReferenceEquals(ResolveVisual(anchor, visible: true), button)) return report;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            tree.Forget(id);
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            // A control can withdraw its children during resolution.
        }
        tree.Forget(id);
        return new(ObservationStatus.StaleTarget, []);
    }
}
