using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal static class VisualCounter
{
    internal static VisualTally WindowTotal(Window window, CancellationToken token)
    {
        window.VerifyAccess();
        return Measure(() => Available(window) && PresentationSource.FromVisual(window)?.RootVisual == window
            ? window : null, "StaleTarget", token);
    }

    internal static bool Available(DependencyObject current) =>
        current is not PasswordBox &&
        current is not UIElement { IsVisible: false } &&
        current is not UIElement { Opacity: <= 0 } &&
        current is not FrameworkElement { IsLoaded: false };

    internal static VisualTally Measure(Func<DependencyObject?> rootOf, string stale, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (rootOf() is not { } root) return new(null, stale);
            var result = Count(root, token);
            token.ThrowIfCancellationRequested();
            return ReferenceEquals(root, rootOf()) ? result : new(null, stale);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            // A custom visual child can cancel its own work independently of our request.
            // Keep the connection alive and never expose application exceptions.
            return new(null, "TreeUnavailable");
        }
    }

    // Count every realized visual, including templates and collapsed descendants.
    // No property projection, data item enumeration or layout pass.
    private static VisualTally Count(DependencyObject root, CancellationToken token)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        int total = 0;
        while (pending.Count != 0)
        {
            var current = pending.Pop();
            token.ThrowIfCancellationRequested();
            total++;
#if NETFRAMEWORK
            // A CLR4 button selection excludes application-defined child accessors.
            // Preserve the established full-window traversal separately.
            if (root is not Window && WindowInspection.HasCustomChildAccess(current, true))
                return new(null, "TreeUnavailable");
#endif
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
