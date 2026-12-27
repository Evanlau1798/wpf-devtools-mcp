using System.Windows;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    internal VisualTally CountVisuals(string? elementId, CancellationToken token)
    {
        window.VerifyAccess();
        if (elementId == null) return VisualCounter.WindowTotal(window, token);
        try
        {
            var result = VisualCounter.Measure(Root, "StaleElement", token);
            if (result.Error == "StaleElement") Forget();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Forget();
            throw;
        }

        DependencyObject? Root()
        {
#if !NETFRAMEWORK
            if (tree.Find(elementId) is { } anchor) return ResolveVisual(anchor);
#endif
            if (!selections.TryGetValue(elementId, out var selection) || Resolve(selection) is not { } node)
                return null;
#if !NETFRAMEWORK
            if (selection.Binding is { } binding && (binding.MetadataOnly || !binding.IsCurrent(node)))
                return null;
#endif
            return node;
        }

        void Forget()
        {
            selections.Remove(elementId);
#if !NETFRAMEWORK
            tree.Forget(elementId);
#endif
        }
    }
}
