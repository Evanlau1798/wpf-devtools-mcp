namespace WpfDevTools.Inspector;

internal sealed record WinUiPart(Guid Instance, int? ParentIndex, string Type, string? Name, string EvidenceProperty);

internal sealed record WinUiTemplate(string OwnerType, WinUiPart[] Nodes, int SkippedBranches)
{
    internal const int Limit = 256;

    internal bool HasFrameworkRoot => Nodes[0].EvidenceProperty is "ItemsView.ScrollView" or "ScrollView.ScrollPresenter";

    internal bool Valid()
    {
        if (!WinUiMessage.ValidName(OwnerType) || Nodes is not { Length: > 0 and <= Limit } ||
            SkippedBranches < 0 || SkippedBranches > Limit - Nodes.Length) return false;
        var seen = new HashSet<Guid>();
        for (int i = 0; i < Nodes.Length; i++)
        {
            var row = Nodes[i];
            if (row == null || row.Instance == Guid.Empty || !seen.Add(row.Instance) ||
                !WinUiMessage.ValidName(row.Type) || row.Name != null && !WinUiMessage.ValidName(row.Name) ||
                (i == 0 ? row.ParentIndex != null : row.ParentIndex is not int p || p < 0 || p >= i)) return false;
            if (row.EvidenceProperty is "FrameworkElement.Width" or "FrameworkElement.Height" or
                "UIElement.Opacity" or "UIElement.Visibility") continue;
            if (i != 0 || Nodes.Length != 1 ||
                (OwnerType, row.Type, row.Name, row.EvidenceProperty) is not
                    (("ItemsView", "ScrollView", "PART_ScrollView", "ItemsView.ScrollView") or
                    ("ScrollView", "ScrollPresenter", "PART_ScrollPresenter", "ScrollView.ScrollPresenter"))) return false;
        }
        return true;
    }
}

// App-declared names are separate from an observed TemplatedParent binding.
internal sealed record DeclaredName(string Name, string Type, int Instance)
{
    internal static bool Valid(DeclaredName[]? entries, string? filter)
    {
        if (entries == null || (filter == null ? entries.Length is < 1 or > 64 : entries.Length > 1))
            return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<int>();
        foreach (var item in entries)
            if (item == null || !WinUiMessage.ValidName(item.Name) || !WinUiMessage.ValidName(item.Type) ||
                filter != null && item.Name != filter || item.Instance is < 0 or >= 64 ||
                !names.Add(item.Name) || !instances.Add(item.Instance)) return false;
        return true;
    }
}
