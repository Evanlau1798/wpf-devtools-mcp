using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed partial class WinAppClient
{
    private readonly VisualPages<WinVisual> tree = new();
    private FieldPath? treeField;

    internal void ClearTree()
    {
        tree.Clear();
        treeField = null;
    }

    private async Task<WinUiTree> ReadStructure(CancellationToken token)
    {
        await ProbeSurface(token);
        using var doc = await Call("VisualTree.enumerate", ["root=" + root], token);
        var result = WinUiTree.Read(doc.RootElement.GetProperty("result"), root);
        await ProbeSurface(token);
        return result;
    }

    internal Task<WinUiLayout?> Layout(string id, FieldPath? field, CancellationToken token) =>
        InspectVisual(id, field, async current =>
        {
            string handle = current.Node.Handle;
            using var doc = await Call("Layout.get", ["root=" + handle, "handle=" + handle], token);
            return WinUiLayout.Read(doc.RootElement.GetProperty("result"), handle);
        }, token);

    internal Task<WinUiValue?> ValueSource(string id, FieldPath? field, string property, CancellationToken token) =>
        InspectVisual(id, field, async current =>
        {
            if (property is "Height" or "Style" or "Template" && current.Node.Type != "Microsoft.UI.Xaml.Controls.Button")
                throw new WinUiFault("UnsupportedProperty");
            // The CLI receives a fixed projection and the validated handle, never client strings.
            var fields = property switch
            {
                "Visibility" => """fields:=["Visibility"]""",
                "Width" => """fields:=["Width"]""",
                "Height" => """fields:=["Height"]""",
                "Style" => """fields:=["Style"]""",
                "Template" => """fields:=["Template"]""",
                _ => throw new WinUiFault("UnsupportedProperty")
            };
            var parent = current.Parent?.Node.Handle;
            using var doc = await Project(current.Node, parent, fields, token);
            return WinUiResponse.Property(doc.RootElement.GetProperty("result"), current.Node, parent, property);
        }, token);

    internal Task<T?> Declaration<T>(string id, FieldPath field, Func<System.Text.Json.JsonElement, T> parse,
        CancellationToken token) where T : class =>
        InspectVisual(id, field, async current =>
        {
            if (current.Node != field.Field || current.Parent?.Node.Handle != field.Parent.Handle ||
                current.Node.Type != "Microsoft.UI.Xaml.Controls.TextBlock")
                throw new WinUiFault("StaleElement");
            using var doc = await Call("Source.get", ["root=" + field.Parent.Handle, "handle=" + field.Field.Handle], token);
            return parse(doc.RootElement.GetProperty("result"));
        }, token);

    private async Task<T?> InspectVisual<T>(string id, FieldPath? field, Func<WinVisual, Task<T>> inspect,
        CancellationToken token) where T : class
    {
        var prior = field == null ? tree.Find(id) : null;
        // No live object was checked. A retired ID says nothing about the active field.
        if (field == null && prior == null) return null;
        try
        {
            var before = await ReadStructure(token);
            var current = prior == null ? before.Select(field) : before.Resolve(prior);
            if (current == null) throw new WinUiFault("StaleElement");
            if (field != null) await VerifyKey(field, token);

            var value = await inspect(current);
            var after = await ReadStructure(token);
            if (after.Resolve(current) is not { } confirmed || field != null && after.Select(field) != confirmed)
                throw new WinUiFault("StaleElement");
            if (field != null) await VerifyKey(field, token);
            return value;
        }
        catch (WinUiFault fault) when (fault.Message == "StaleElement")
        {
            tree.Forget(id);
            throw;
        }
    }

    internal async Task<int?> CountTreeSelection(string id, CancellationToken token)
    {
        var prior = tree.Find(id);
        if (prior == null) return null;
        var scan = await ReadStructure(token);
        var current = scan.Resolve(prior);
        if (current == null) tree.Forget(id);
        return current?.Size;
    }

    internal async Task<TreeResult> VisualTree(TreeQuery query, string? id, FieldPath? field, CancellationToken token)
    {
        if (query.Cursor != null && !tree.CanResume(query.Cursor))
            return TreeResult.Failure("StaleCursor");
        var prior = id == null ? null : tree.Find(id);
        if (id != null && prior == null && field == null) return TreeResult.Failure("StaleElement");
        var scan = await ReadStructure(token);
        if (query.Cursor != null)
        {
            if (!scan.Unchanged(tree.Entries)) return tree.Changed();
            if (treeField != null) await VerifyKey(treeField, token);
            return tree.Next(scan.Count);
        }

        var current = prior == null ? scan.Select(field) : scan.Resolve(prior);
        if (current == null)
        {
            tree.Forget(id!);
            return TreeResult.Failure("StaleElement");
        }
        if (field != null) await VerifyKey(field, token);
        treeField = field;
        return tree.Start(query, id == null ? "winui-surface" : "element", scan.Project(current, query.Depth), scan.Count);
    }
}
