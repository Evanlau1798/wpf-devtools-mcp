using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

// The object graph is rooted in a live SDK selection. A page retains only weak
// references and structure. Template-generated visual parents are not owners.
internal sealed class WinUiContentTree(bool visualOnly = false)
{
    private sealed class Stamp(object node)
    {
        private readonly WeakReference<object> instance = new(node);
        internal bool? Matches(object item) =>
            instance.TryGetTarget(out var previous) ? ReferenceEquals(previous, item) : null;
    }

    private readonly VisualPages<Stamp> pages = new();
    private TreeQuery? original;

    internal TreeResult Inspect(FrameworkElement root, TreeQuery query, Func<bool> current,
        CancellationToken token)
    {
        try
        {
            if (query.Cursor is { } cursor)
            {
                if (!pages.CanResume(cursor) || original == null) return TreeResult.Failure("StaleCursor");
            }
            else
            {
                pages.Clear();
                original = query;
            }
            var rows = new List<LogicalRow>();
            if (!Collect(root, original.Depth, visualOnly, rows, token)) return Limit();
            int logical = visualOnly ? 0 : rows.Count;
            if (original.CompareVisual == true && !Collect(root, original.Depth, true, rows, token)) return Limit();
            var entries = new List<TreeEntry<Stamp>>(rows.Count);
            TreeProjection.Append(entries, rows, logical, original, static _ => true,
                static row => row.Skipped != "Protected" &&
                    row.Node is FrameworkElement { Name: { Length: > 0 } name } ? name : null,
                static item => new Stamp(item), token);
            if (!current()) return pages.Changed();
            if (query.Cursor == null) return pages.Start(query, "element", entries, entries.Count);
            if (entries.Count != pages.Entries.Count) return pages.Changed();
            bool lost = false;
            for (int i = 0; i < entries.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var old = pages.Entries[i];
                bool? same = old.Anchor.Matches(rows[i].Node);
                if (same == false || old != (entries[i] with { Anchor = old.Anchor })) return pages.Changed();
                lost |= same == null;
            }
            // A collected wrapper cannot prove replacement. Only report a change
            // if a structural difference or a live instance established it.
            if (!lost) return pages.Next(entries.Count);
            pages.Clear();
            return TreeResult.Failure("TreeUnavailable");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            pages.Clear();
            throw;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            pages.Clear();
            return TreeResult.Failure("TreeUnavailable");
        }

        TreeResult Limit()
        {
            pages.Clear();
            return TreeResult.Failure(query.Cursor == null ? "TreeLimit" : "TreeChanged");
        }
    }

    internal static bool Collect(FrameworkElement root, int? depth, bool visual,
        List<LogicalRow> rows, CancellationToken token)
    {
        var pending = new Stack<(DependencyObject Node, int? Parent, int Depth)>();
        pending.Push((root, null, 0));
        while (pending.TryPop(out var item))
        {
            token.ThrowIfCancellationRequested();
            int index = rows.Count;
            int available = VisualTally.Limit - index - pending.Count - 1;
            if (available < 0) return false;
            var children = new List<DependencyObject>();
            string? skipped = item.Node switch
            {
                PasswordBox or TextBox or RichEditBox or NumberBox or AutoSuggestBox => "Protected",
                ItemsControl or ItemsRepeater => "Items",
                _ => null
            };
            if (skipped == null)
            {
                if (visual)
                {
                    int count = VisualTreeHelper.GetChildrenCount(item.Node);
                    if (count < 0 || count > available) return false;
                    for (int i = 0; i < count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        children.Add(VisualTreeHelper.GetChild(item.Node, i));
                    }
                }
                else
                {
                    skipped = Content(item.Node, children, available, token);
                    if (skipped == "Limit" || children.Count > available) return false;
                }
            }
            rows.Add(new(item.Node, item.Parent, item.Depth, children.Count, skipped));
            if (item.Depth == depth) continue;
            for (int i = children.Count - 1; i >= 0; i--)
                pending.Push((children[i], index, item.Depth + 1));
        }
        return true;
    }

    internal static string? Content(DependencyObject node, List<DependencyObject> children,
        int available, CancellationToken token)
    {
        switch (node)
        {
            case Panel panel:
                if (panel.Children.Count > available) return "Limit";
                foreach (var child in panel.Children)
                {
                    token.ThrowIfCancellationRequested();
                    children.Add(child);
                }
                break;
            case Border { Child: { } child }:
                children.Add(child);
                break;
            case Border or Run:
                return null;
            case ContentControl owner:
                var slot = owner.ReadLocalValue(ContentControl.ContentProperty);
                if (slot == null) return null;
                if (slot is not FrameworkElement content) return "Unverified";
                children.Add(content);
                break;
            case TextBlock block:
                return Inlines(block.Inlines);
            case Span span:
                return Inlines(span.Inlines);
            default:
                return "Unverified";
        }
        foreach (var item in children)
            if (item is not FrameworkElement element || !ReferenceEquals(node, element.Parent))
            {
                children.Clear();
                return "Unverified";
            }
        return null;

        string? Inlines(InlineCollection collection)
        {
            if (collection.Count > available) return "Limit";
            foreach (var inline in collection)
            {
                token.ThrowIfCancellationRequested();
                children.Add(inline);
            }
            return null;
        }
    }
}
