using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    // Logical content includes plain data, strings and document nodes. Keep identity
    // weak, never serialize content or use application equality to match the trees.
    private sealed class LogicalStamp(object node)
    {
        private readonly WeakReference<object>? instance =
            node is string || node.GetType().IsValueType ? null : new(node);

        private readonly WeakReference<object>? data =
            node is FrameworkElement or FrameworkContentElement && node is not (PasswordBox or TextBoxBase) &&
            StoredValue.Get((DependencyObject)node, FrameworkElement.DataContextProperty) is { } row ? new(row) : null;

        internal bool Matches(LogicalStamp current) =>
            Same(instance, current.instance) && Same(data, current.data);

        private static bool Same(WeakReference<object>? first, WeakReference<object>? second) =>
            first == null ? second == null : second != null && first.TryGetTarget(out var a) &&
            second.TryGetTarget(out var b) && ReferenceEquals(a, b);
    }

    private sealed record LogicalRow(object Node, int? Parent, int Depth, int Children, string? Skipped);
    private sealed record LogicalSnapshot(VisualAddress Root, TreeQuery Query);
    private readonly VisualPages<LogicalStamp> logicalPages = new();
    private LogicalSnapshot? logicalSnapshot;

    private void ClearLogicalTree()
    {
        logicalSnapshot = null;
        logicalPages.Clear();
    }

    private bool RequiresCustomChildren(string id)
    {
        if (tree.Find(id) is { } address) return address.RequiresCustomChildren();
        if (!selections.TryGetValue(id, out var selection)) return false;
        DependencyObject parent = window;
        foreach (var step in selection.Path)
        {
            if (SkipChildren(parent, true) != null) return true;
            if (!step.Instance.TryGetTarget(out var child)) break;
            parent = child;
        }
        return false;
    }

    internal TreeResult LogicalTree(string? elementId, TreeQuery query, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            token.ThrowIfCancellationRequested();
            if (!query.Valid(elementId, true)) return TreeResult.Failure("InvalidTreeQuery");
            var continuation = query.Cursor != null;
            if (query.Cursor is { } cursor)
            {
                if (!logicalPages.CanResume(cursor) || logicalSnapshot == null)
                    return TreeResult.Failure("StaleCursor");
            }
            else
            {
                ClearLogicalTree();
                // TreeRoot and ResolveVisual verify child slots through the visual parent.
                // Check both kinds of immutable path before any of those accessors can run.
                if (elementId != null && RequiresCustomChildren(elementId)) return Reject("TreeUnavailable");
                if (TreeRoot(elementId) is not { } anchor)
                    return TreeResult.Failure(elementId == null ? "StaleTarget" : "StaleElement");
                logicalSnapshot = new(anchor, query);
            }
            var snapshot = logicalSnapshot!;
            if (ResolveVisual(snapshot.Root) is not { } root)
                return Reject(continuation ? "TreeChanged" : elementId == null ? "StaleTarget" : "StaleElement");

            // Capture both projections in the same Dispatcher operation before filtering.
            // A continuation checks the original identities and edges all over again.
            if (!Project(root, snapshot.Query, token, out var entries))
                return Reject(continuation ? "TreeChanged" : "TreeLimit");
            if (!ReferenceEquals(root, ResolveVisual(snapshot.Root))) return Reject("TreeChanged");
            if (!continuation)
                return logicalPages.Start(query, elementId == null ? "wpf-window" : "element", entries, entries.Count);

            var previous = logicalPages.Entries;
            if (previous.Count != entries.Count) return Reject("TreeChanged");
            for (var i = 0; i < entries.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var old = previous[i];
                if (!old.Anchor.Matches(entries[i].Anchor) || old != (entries[i] with { Anchor = old.Anchor }))
                    return Reject("TreeChanged");
            }
            return logicalPages.Next(entries.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ClearLogicalTree();
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            return Reject("TreeUnavailable");
        }

        TreeResult Reject(string error)
        {
            ClearLogicalTree();
            return TreeResult.Failure(error);
        }
    }

    private static bool Project(DependencyObject root, TreeQuery query, CancellationToken token,
        out List<TreeEntry<LogicalStamp>> entries)
    {
        var rows = new List<LogicalRow>();
        entries = [];
        if (!Collect(root, false, query.Depth, rows, token)) return false;
        int firstVisual = rows.Count;
        bool compare = query.CompareVisual == true;
        if (compare && !Collect(root, true, query.Depth, rows, token)) return false;

        var logical = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var visual = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        bool logicalComplete = true, visualComplete = true;
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            bool first = i < firstVisual;
            if (row.Skipped != null || row.Depth == query.Depth && row.Children > 0)
            {
                if (first) logicalComplete = false;
                else visualComplete = false;
            }
            if (compare && row.Node is DependencyObject)
            {
                var map = first ? logical : visual;
                // Ambiguous occurrences cannot establish a one-to-one match.
                if (!map.TryAdd(row.Node, i)) map[row.Node] = -1;
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            bool first = i < firstVisual;
            var side = first ? "Logical" : "Visual";
            int? other = null;
            string? presence = null;
            if (compare)
            {
                bool complete = first ? visualComplete : logicalComplete;
                if ((first ? visual : logical).TryGetValue(row.Node, out int index))
                {
                    if (index >= 0 && (first ? logical : visual)[row.Node] == i) other = index;
                    presence = other.HasValue ? "Both" : "Unknown";
                }
                else presence = complete ? side + "Only" : "Unknown";
            }
            string? name = row.Node is FrameworkElement or FrameworkContentElement && row.Skipped != "Protected"
                ? ((DependencyObject)row.Node).ReadLocalValue(FrameworkElement.NameProperty) as string : null;
            var relation = new TreeRelation(side, presence, other, row.Skipped);
            entries.Add(new(row.Parent, row.Depth, row.Node.GetType().Name, name, row.Children,
                new LogicalStamp(row.Node), false, relation));
        }
        return true;
    }

    private static bool Collect(DependencyObject root, bool visual, int? limit, List<LogicalRow> rows,
        CancellationToken token)
    {
        var pending = new Stack<(object Node, int? Parent, int Depth)>();
        pending.Push((root, null, 0));
        while (pending.TryPop(out var item))
        {
            token.ThrowIfCancellationRequested();
            int index = rows.Count;
            if (index == VisualTally.Limit) return false;
            var children = new List<object>();
            var skip = SkipChildren(item.Node, visual);
            if (skip == null && item.Node is DependencyObject node)
            {
                int available = VisualTally.Limit - index - pending.Count - 1;
                if (visual)
                {
                    int count = VisualTreeHelper.GetChildrenCount(node);
                    if (count < 0 || count > available) return false;
                    for (var i = 0; i < count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        children.Add(VisualTreeHelper.GetChild(node, i));
                    }
                }
                else if (node is FrameworkElement or FrameworkContentElement)
                {
                    foreach (object? child in LogicalTreeHelper.GetChildren(node))
                    {
                        token.ThrowIfCancellationRequested();
                        if (children.Count >= available) return false;
                        if (child != null) children.Add(child);
                    }
                }
            }
            rows.Add(new(item.Node, item.Parent, item.Depth, children.Count, skip));
            if (item.Depth == limit) continue;
            for (var i = children.Count - 1; i >= 0; i--)
                pending.Push((children[i], index, item.Depth + 1));
        }
        return true;
    }

    private static string? SkipChildren(object node, bool visual)
    {
        if (node is PasswordBox or TextBoxBase) return "Protected";
        if (node is not DependencyObject) return null;
        // LogicalTreeHelper and VisualTreeHelper can invoke application overrides.
        // Check all declaring types so a hidden property cannot mask an override.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic |
            BindingFlags.Public | BindingFlags.DeclaredOnly;
        for (var t = node.GetType(); t != null && t != typeof(DependencyObject); t = t.BaseType)
        {
            if (t.Assembly == typeof(FrameworkElement).Assembly || t.Assembly == typeof(Visual).Assembly) continue;
            if (visual ? t.GetMethod("get_VisualChildrenCount", flags) != null ||
                t.GetMethod("GetVisualChild", flags) != null : t.GetMethod("get_LogicalChildren", flags) != null)
                return "CustomChildren";
        }
        return null;
    }
}
