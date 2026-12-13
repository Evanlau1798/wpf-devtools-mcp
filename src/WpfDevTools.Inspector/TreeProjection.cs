namespace WpfDevTools.Inspector;

internal sealed record LogicalRow(object Node, int? Parent, int Depth, int Children, string? Skipped);

// Both frameworks capture their own edges. Compare only instances in the same UI turn.
internal static class TreeProjection
{
    internal static void Append<T>(List<TreeEntry<T>> entries, List<LogicalRow> rows, int firstVisual,
        TreeQuery query, Func<object, bool> identifiable, Func<LogicalRow, string?> nameOf, Func<object, T> stamp,
        CancellationToken token) where T : class
    {
        bool compare = query.CompareVisual == true;
        var logical = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var visual = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        bool logicalComplete = true, visualComplete = true;
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            bool first = i < firstVisual;
            if (row.Skipped != null || row.Depth == query.Depth && row.Children > 0)
            {
                if (first) logicalComplete = false;
                else visualComplete = false;
            }
            if (compare && identifiable(row.Node))
            {
                var map = first ? logical : visual;
                // Ambiguous occurrences cannot establish a one-to-one match.
                if (!map.TryAdd(row.Node, i)) map[row.Node] = -1;
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            bool first = i < firstVisual;
            var side = first ? "Logical" : "Visual";
            int? other = null;
            string? presence = null;
            if (compare)
            {
                bool complete = first ? visualComplete : logicalComplete;
                if ((first ? visual : logical).TryGetValue(row.Node, out int index))
                {
                    if (index >= 0 && (first ? logical : visual)[row.Node] == i) other = index;
                    presence = other.HasValue ? "Both" : "Unknown";
                }
                else presence = complete ? side + "Only" : "Unknown";
            }
            var relation = new TreeRelation(side, presence, other, row.Skipped);
            entries.Add(new(row.Parent, row.Depth, row.Node.GetType().Name, nameOf(row), row.Children,
                stamp(row.Node), false, relation));
        }
    }
}
