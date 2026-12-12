using System.Text.Json;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

// A handle identifies a visual, not the current data item of a recycled container.
internal sealed class WinVisual(VisualNode node, WinVisual? parent, int slot, int position, int children)
{
    internal VisualNode Node { get; } = node;
    internal WinVisual? Parent { get; } = parent;
    internal int Slot { get; } = slot;
    internal int Position { get; } = position;
    internal int Children { get; } = children;
    internal int Depth { get; } = parent == null ? 0 : parent.Depth + 1;
    internal int Size { get; set; }
    internal string ShortType { get; } = node.Type[(node.Type.LastIndexOf('.') + 1)..];
    internal bool Protected { get; } = parent?.Protected == true || node.Type.EndsWith(".PasswordBox",
        StringComparison.Ordinal) || node.Type == "PasswordBox";
    internal bool Recycled { get; } = parent?.Recycled == true || node.Type.Split('.').Last() is
        "ItemsRepeater" or "ItemsPresenter" or "ItemsStackPanel" or "VirtualizingStackPanel" or
        "ItemsWrapGrid" or "GridViewItem" or "ListViewItem" or "TreeViewItem" or "SelectorBarItem" or "ComboBoxItem";

    internal bool Matches(WinVisual other)
    {
        if (Recycled || Protected || other.Recycled || other.Protected) return false;
        WinVisual? left = this;
        WinVisual? right = other;
        while (left != null && right != null)
        {
            if (left.Node != right.Node || left.Slot != right.Slot) return false;
            left = left.Parent;
            right = right.Parent;
        }
        return left == null && right == null;
    }
}

internal sealed class WinUiTree
{
    private readonly List<WinVisual> nodes = [];
    private readonly Dictionary<string, WinVisual> handles = new(StringComparer.Ordinal);
    internal int Count => nodes.Count;

    internal static WinUiTree Read(JsonElement tree, string root)
    {
        if (tree.GetArrayLength() != 1 || WinUiResponse.Handle(tree[0]) != root)
            throw new WinUiFault("WinUiWindowChanged");
        var parsed = new WinUiTree();
        parsed.Visit(tree[0], null, 0);
        return parsed;
    }

    private void Visit(JsonElement item, WinVisual? parent, int slot)
    {
        if (nodes.Count >= VisualTally.Limit) throw new WinUiFault("TreeLimit");
        var node = new VisualNode(WinUiResponse.Handle(item),
            item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
            item.GetProperty("type").GetString() ?? "");
        var children = item.GetProperty("children");
        int count = children.GetArrayLength();
        var visual = new WinVisual(node, parent, slot, nodes.Count, count);
        if (!handles.TryAdd(node.Handle, visual) || visual.ShortType.Length == 0 ||
            item.GetProperty("childCount").GetInt32() != count) throw new WinUiFault();
        nodes.Add(visual);
        int index = 0;
        foreach (var child in children.EnumerateArray()) Visit(child, visual, index++);
        visual.Size = nodes.Count - visual.Position;
    }

    internal FieldPath Locate(string name, string automationId)
    {
        FieldPath? match = null;
        foreach (var field in nodes)
        {
            if (field.Node.Name != name) continue;
            if (match != null) throw new WinUiFault("AmbiguousField");
            if (field.Recycled || field.Protected || field.Parent is not { } parent ||
                parent.Parent is not { } region ||
                field.Node.Type != "Microsoft.UI.Xaml.Controls.TextBlock" ||
                !SupportedContainer(parent.Node.Type) || !SupportedContainer(region.Node.Type))
                throw new WinUiFault("UnsupportedField");
            match = new(region.Node, parent.Node, field.Node, automationId);
        }
        return match ?? throw new WinUiFault("FieldNotFound");
    }

    private static bool SupportedContainer(string type) => type is
        "Microsoft.UI.Xaml.Controls.Grid" or "Microsoft.UI.Xaml.Controls.StackPanel" or
        "Microsoft.UI.Xaml.Controls.Border" or "Microsoft.UI.Xaml.Controls.RelativePanel" or
        "CommunityToolkit.WinUI.Controls.SwitchPresenter";

    internal WinVisual Select(FieldPath? selected)
    {
        if (selected == null) return nodes[0];
        if (Locate(selected.Field.Name, selected.AutomationId) != selected) throw new WinUiFault("StaleElement");
        return handles[selected.Field.Handle];
    }

    internal WinVisual? Resolve(WinVisual prior) =>
        handles.TryGetValue(prior.Node.Handle, out var current) && current.Matches(prior) ? current : null;

    internal List<TreeEntry<WinVisual>> Project(WinVisual root, int? depth)
    {
        var entries = new List<TreeEntry<WinVisual>>();
        var positions = new Dictionary<int, int>();
        for (int i = root.Position; i < root.Position + root.Size; i++)
        {
            var visual = nodes[i];
            int relative = visual.Depth - root.Depth;
            if (relative > depth) continue;
            positions.Add(i, entries.Count);
            entries.Add(new(relative == 0 ? null : positions[visual.Parent!.Position], relative,
                visual.ShortType, visual.Protected ? null : visual.Node.Name, visual.Children,
                visual, !visual.Protected && !visual.Recycled));
        }
        return entries;
    }

    internal bool Unchanged(IReadOnlyList<TreeEntry<WinVisual>> prior)
    {
        if (Resolve(prior[0].Anchor) == null) return false;
        foreach (var entry in prior)
        {
            var old = entry.Anchor;
            if (!handles.TryGetValue(old.Node.Handle, out var current) || old.Node != current.Node ||
                old.Slot != current.Slot || old.Children != current.Children ||
                old.Parent?.Node.Handle != current.Parent?.Node.Handle) return false;
        }
        return true;
    }
}
