using System.Windows;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    internal string InvalidateLayout(string? id, Func<bool> peer, CancellationToken token)
    {
        window.VerifyAccess();
        if (id != null && RequiresCustomChildren(id) || TreeRoot(id) is not { } address ||
            ResolveVisual(address) is not FrameworkElement { IsLoaded: true } target ||
            token.IsCancellationRequested || !peer()) return "StaleElement";
        target.InvalidateMeasure();
        return "Requested";
    }
}
