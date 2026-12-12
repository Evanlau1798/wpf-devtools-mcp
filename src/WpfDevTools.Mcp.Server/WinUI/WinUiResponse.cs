using System.Runtime.CompilerServices;
using System.Text.Json;

[assembly: InternalsVisibleTo("WpfDevTools.Tests.Unit")]

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed class WinUiFault(string code = "InvalidWinUiReply") : Exception(code);
internal sealed record VisualNode(string Handle, string Name, string Type);
internal sealed record FieldPath(VisualNode Region, VisualNode Parent, VisualNode Field, string AutomationId);

internal static class WinUiResponse
{
    internal static string Handle(JsonElement node, string key = "handle")
    {
        string? text = node.GetProperty(key).GetString();
        if (!ulong.TryParse(text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number) || number == 0 || text![0] == '0')
            throw new WinUiFault();
        return text;
    }

    internal static FieldPath Locate(JsonElement tree, string root, string name, string automationId) =>
        Scan(tree, root, name, automationId).Match ?? throw new WinUiFault("FieldNotFound");

    internal static int Count(JsonElement tree, string root, FieldPath? selected)
    {
        var scan = Scan(tree, root, selected?.Field.Name, selected?.AutomationId);
        if (scan.Match != selected) throw new WinUiFault("StaleElement");
        return selected == null ? scan.Total : scan.Branch;
    }

    private static (FieldPath? Match, int Total, int Branch) Scan(JsonElement tree, string root,
        string? name, string? automationId)
    {
        if (tree.GetArrayLength() != 1 || Handle(tree[0]) != root)
            throw new WinUiFault("WinUiWindowChanged");

        HashSet<string> seen = new(StringComparer.Ordinal);
        FieldPath? match = null;
        int branch = 0;
        Visit(tree[0], null, null, false);
        return (match, seen.Count, branch);

        void Visit(JsonElement item, VisualNode? parent, VisualNode? region, bool recycled)
        {
            var node = new VisualNode(Handle(item), item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                item.GetProperty("type").GetString() ?? "");
            var children = item.GetProperty("children");
            int prior = seen.Count;
            if (prior >= Inspector.VisualTally.Limit) throw new WinUiFault("TreeLimit");
            if (!seen.Add(node.Handle) || node.Type.Length == 0 ||
                item.GetProperty("childCount").GetInt32() != children.GetArrayLength())
                throw new WinUiFault();

            // A recycled presenter can keep its handle when the underlying record changes.
            recycled |= node.Type.Split('.').Last() is "ItemsRepeater" or "ItemsPresenter" or
                "ItemsStackPanel" or "VirtualizingStackPanel" or "ItemsWrapGrid" or "GridViewItem" or
                "ListViewItem" or "TreeViewItem" or "SelectorBarItem" or "ComboBoxItem";
            if (node.Name == name)
            {
                if (match != null) throw new WinUiFault("AmbiguousField");
                if (recycled || parent == null || region == null ||
                    node.Type != "Microsoft.UI.Xaml.Controls.TextBlock" ||
                    !SupportedContainer(parent.Type) || !SupportedContainer(region.Type))
                    throw new WinUiFault("UnsupportedField");
                match = new(region, parent, node, automationId!);
            }
            foreach (var child in children.EnumerateArray()) Visit(child, node, parent, recycled);
            if (node.Name == name) branch = seen.Count - prior;
        }
    }

    private static bool SupportedContainer(string type) => type is
        "Microsoft.UI.Xaml.Controls.Grid" or "Microsoft.UI.Xaml.Controls.StackPanel" or
        "Microsoft.UI.Xaml.Controls.Border" or "Microsoft.UI.Xaml.Controls.RelativePanel" or
        "CommunityToolkit.WinUI.Controls.SwitchPresenter";

    // A successful command may still be incomplete, or have performed zero property reads.
    internal static string Project(JsonElement result, VisualNode node, string? parent, string? automationId,
        WinUiProjection projection)
    {
        bool includeText = projection is WinUiProjection.Text or WinUiProjection.TextBinding;
        if (includeText && automationId == null) throw new WinUiFault();
        var scope = result.GetProperty("scope");
        var matches = result.GetProperty("matches");
        if (!result.GetProperty("ok").GetBoolean() || result.GetProperty("status").GetString() != "read" ||
            !result.GetProperty("complete").GetBoolean() || result.GetProperty("truncated").GetBoolean() ||
            result.GetProperty("scopeNodes").GetInt32() != 1 || result.GetProperty("censusNodes").GetInt32() < 1 ||
            result.GetProperty("evaluated").GetInt32() != 1 || result.GetProperty("unevaluated").GetInt32() != 0 ||
            result.GetProperty("propertyReads").GetInt32() != 1 || result.GetProperty("propertyRows").GetInt32() < 1 ||
            result.GetProperty("reasons").EnumerateObject().Any() || result.GetProperty("context").GetArrayLength() != 0 ||
            Handle(scope, "rootHandle") != node.Handle || scope.GetProperty("depth").GetInt32() != 0 ||
            scope.GetProperty("authored").GetBoolean() || scope.GetProperty("ofType").GetString() != "" ||
            matches.GetArrayLength() != 1)
            throw new WinUiFault();

        var row = matches[0];
        if (Handle(row) != node.Handle || row.GetProperty("depth").GetInt32() != 0 ||
            row.GetProperty("context").GetBoolean() || row.GetProperty("type").GetString() != node.Type ||
            row.GetProperty("name").GetString() != node.Name ||
            parent != null && Handle(row, "parentHandle") != parent)
            throw new WinUiFault("StaleElement");

        var fields = row.GetProperty("fields");
        if (projection == WinUiProjection.Key)
        {
            if (automationId == null || fields.GetArrayLength() != 1 ||
                !row.GetProperty("uniqueName").GetBoolean() ||
                Value("AutomationProperties.AutomationId", "Windows.Foundation.String") != automationId)
                throw new WinUiFault("StaleElement");
            return "";
        }
        if (fields.GetArrayLength() != (automationId == null ? 1 : includeText ? 3 : 2)) throw new WinUiFault();
        var visibility = Value("Visibility", "Microsoft.UI.Xaml.Visibility");
        if (visibility is not ("Visible" or "Collapsed")) throw new WinUiFault();
        if (projection == WinUiProjection.VisibilitySource)
        {
            // Only the winning source for this one projected property was observed.
            if (automationId != null || !fields[0].TryGetProperty("valueSource", out var source) ||
                source.ValueKind != JsonValueKind.String || source.GetString() is not ("Local" or "Style" or "Default"))
                throw new WinUiFault("SourceUnavailable");
            return source.GetString()!;
        }
        if (automationId == null) return visibility;
        if (!row.GetProperty("uniqueName").GetBoolean() || (includeText && visibility != "Visible") ||
            Value("AutomationProperties.AutomationId", "Windows.Foundation.String") != automationId)
            throw new WinUiFault("StaleElement");

        if (!includeText) return visibility;
        foreach (var field in fields.EnumerateArray())
        {
            if (field.GetProperty("name").GetString() != "Text") continue;
            if (field.GetProperty("valueType").GetString() != "Windows.Foundation.String" ||
                !field.TryGetProperty("value", out var raw) || raw.ValueKind != JsonValueKind.String)
                throw new WinUiFault();

            string? state = field.GetProperty("valueState").GetString();
            bool bound = state == "binding" &&
                field.TryGetProperty("valueSource", out var origin) && origin.ValueEquals("Binding") &&
                field.TryGetProperty("bindingState", out var binding) && binding.ValueEquals("known");
            if (state != "value" && !bound) throw new WinUiFault();
            string text = raw.GetString()!;
            if (text.Length > 512) throw new WinUiFault("FieldTooLong");
            // A compiled x:Bind and a literal can share the same Local projection.
            if (projection == WinUiProjection.TextBinding) return bound ? "Binding" : "Unknown";
            return text;
        }
        throw new WinUiFault();

        string Value(string name, string type)
        {
            foreach (var field in fields.EnumerateArray())
                if (field.GetProperty("name").GetString() == name &&
                    field.GetProperty("valueState").GetString() == "value" &&
                    field.GetProperty("valueType").GetString() == type &&
                    field.GetProperty("value").GetString() is { } value) return value;
            throw new WinUiFault();
        }
    }
}
