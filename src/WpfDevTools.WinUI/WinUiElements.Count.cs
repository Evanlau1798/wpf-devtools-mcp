using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal WinUiMessage InspectCount(WinUiMessage request, Func<bool> connected, CancellationToken token)
    {
        if (request.Method == "contentCount") return Measure(root);

        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session ||
            active.Generation != request.Generation || !connected() || !active.CurrentVisual()) return stale;
        var reply = Measure(active.Field);
        return connected() && active.CurrentVisual() ? reply : stale;

        WinUiMessage Measure(FrameworkElement start)
        {
            var count = CountVisuals(start, token);
            return request with { VisualTotal = count.Total, Error = count.Error };
        }
    }

    internal static VisualTally CountVisuals(FrameworkElement start, CancellationToken token)
    {
        try
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(start);
            int total = 0;
            while (stack.TryPop(out var parent))
            {
                token.ThrowIfCancellationRequested();
                total++;
                int count = VisualTreeHelper.GetChildrenCount(parent);
                if (count > VisualTally.Limit - total - stack.Count) return new(null, "TreeLimit");
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    stack.Push(VisualTreeHelper.GetChild(parent, i));
                }
            }
            return new(total);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return new(null, "TreeUnavailable");
        }
    }
}
