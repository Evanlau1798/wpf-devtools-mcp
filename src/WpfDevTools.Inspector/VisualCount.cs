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
            if (tree.Find(elementId) is { } anchor) return ResolveVisual(anchor);
            if (!selections.TryGetValue(elementId, out var selection) || Resolve(selection) is not { } node)
                return null;
            if (selection.Binding is { } binding && (binding.MetadataOnly || !binding.IsCurrent(node)))
                return null;
            return node;
        }

        void Forget()
        {
            selections.Remove(elementId);
            tree.Forget(elementId);
        }
    }
}
