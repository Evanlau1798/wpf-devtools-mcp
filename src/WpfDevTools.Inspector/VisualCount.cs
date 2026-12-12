using System.Windows;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record VisualTally(int? Total, string? Error = null)
{
    internal const int Limit = 12000;
}

public sealed partial class WindowInspection
{
    internal VisualTally CountVisuals(string? elementId, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            token.ThrowIfCancellationRequested();
            if (Root() is not { } root) return Stale();
            var result = Count(root, token);
            token.ThrowIfCancellationRequested();
            return ReferenceEquals(root, Root()) ? result : Stale();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (elementId != null)
            {
                selections.Remove(elementId);
                tree.Forget(elementId);
            }
            throw;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            // A custom visual child can cancel its own work independently of our request.
            // Keep the connection alive and never expose application exceptions.
            return new(null, "TreeUnavailable");
        }

        DependencyObject? Root()
        {
            if (elementId == null)
                return Available(window) && PresentationSource.FromVisual(window)?.RootVisual == window ? window : null;
            if (tree.Find(elementId) is { } anchor) return ResolveVisual(anchor);
            if (!selections.TryGetValue(elementId, out var selection) || Resolve(selection) is not { } node)
                return null;
            if (selection.Binding is { } binding && (binding.MetadataOnly || !binding.IsCurrent(node)))
                return null;
            return node;
        }

        VisualTally Stale()
        {
            if (elementId != null)
            {
                selections.Remove(elementId);
                tree.Forget(elementId);
            }
            return new(null, elementId == null ? "StaleTarget" : "StaleElement");
        }
    }

    // Count every realized visual, including templates and collapsed descendants.
    // No property projection, data item enumeration or layout pass.
    private static VisualTally Count(DependencyObject root, CancellationToken token)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        int total = 0;
        while (pending.TryPop(out var current))
        {
            token.ThrowIfCancellationRequested();
            total++;
            int count = VisualTreeHelper.GetChildrenCount(current);
            if (count < 0) return new(null, "TreeUnavailable");
            if (count > VisualTally.Limit - total - pending.Count) return new(null, "TreeLimit");
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                pending.Push(VisualTreeHelper.GetChild(current, i));
            }
        }
        return new(total);
    }
}
