using System.Text.Json;
using Microsoft.UI.Xaml;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal WinUiMessage Bindings(WinUiMessage request, Func<bool> connected, CancellationToken token)
    {
        WinUiMessage Failure(string error) => request with { Error = error };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation)
            return Failure("StaleElement");
        if (active.ListOnly) return Failure("Unsupported");
        bool Current() => connected() && active.CurrentInstance();
        try
        {
            if (!Current()) return Failure("StaleElement");
            var rows = new List<LogicalRow>();
            if (!WinUiContentTree.Collect(active.Field, null, true, rows, token)) return Failure("BindingLimit");
            List<BindingNode> bindings = [];
            int skipped = 0, unknown = 0;
            for (int index = 0; index < rows.Count; ++index)
            {
                token.ThrowIfCancellationRequested();
                var row = rows[index];
                if (row.Skipped != null)
                {
                    ++skipped;
                    continue;
                }
                if (row.Node is not FrameworkElement node ||
                    WinUiSources.Resolve(node, request.PropertyName) is not { } property) continue;
                // Observe the existing expression directly. A single-field inspection may also issue update IDs.
                var fact = WinUiSources.BindingFact(node, property, request);
                if (fact.Kind == "Unknown")
                {
                    ++unknown;
                    continue;
                }
                if (bindings.Count == BindingSnapshot.Limit) return Failure("BindingLimit");
                string type = node.GetType().Name;
                bindings.Add(new(index, row.Depth, WinUiMessage.ValidName(type) ? type : "FrameworkElement",
                    WinUiMessage.ValidName(node.Name) ? node.Name : null, fact));
            }
            if (!Current()) return Failure("StaleElement");
            BindingSnapshot snapshot = new(rows.Count, skipped, unknown, bindings.ToArray());
            if (!snapshot.Valid(request)) return Failure("DataUnavailable");
            var result = request with { BindingTree = snapshot };
            return JsonSerializer.SerializeToUtf8Bytes(result, PipeFrame.Options).Length <= PipeFrame.MaxBytes
                ? result : Failure("BindingLimit");
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException or AccessViolationException))
        {
            return Failure("DataUnavailable");
        }
    }
}
