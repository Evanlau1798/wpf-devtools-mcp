using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record TreeQuery(int? Depth = null, string? Filter = null, bool? Compact = null,
    int? PageSize = null, string? Cursor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CompareVisual = null)
{
    internal bool Valid(string? elementId, bool logical = false)
    {
        if (CompareVisual != null && (!logical || Cursor != null)) return false;
        if (Cursor != null)
            return IsId(Cursor) && elementId == null && Depth == null && Filter == null &&
                Compact == null && PageSize == null;
        return (elementId == null || IsId(elementId)) && Depth is not < 0 &&
            PageSize is not (< 1 or > 64) &&
            (Filter == null || Filter.Length <= 128 && !string.IsNullOrWhiteSpace(Filter));
    }

    private static bool IsId(string value) => value.Length == 32 && Guid.TryParseExact(value, "N", out _);
}

internal sealed record TreeRelation(string Side, string? Presence, int? OtherIndex, string? Skipped);

internal sealed record TreeNode(int Index, int? ParentIndex, int Depth, string Type, string? ElementId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ChildCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeRelation? Relation = null);

internal sealed record TreePage(string SnapshotId, string RootKind, int Scanned, int Visited, int Matched,
    bool DepthLimited, string? NextCursor, IReadOnlyList<TreeNode> Nodes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SkippedBranches = 0);

internal sealed record TreeResult(TreePage? Page, string? Error = null)
{
    internal static TreeResult Failure(string error) => new(null, error);

    internal bool ValidContent(TreeQuery query, bool visual = false)
    {
        if (Page is not { } page)
            return Error is "StaleElement" or "StaleCursor" or "TreeChanged" or "TreeLimit" or "TreeUnavailable";
        if (Error != null || page.RootKind != "element" || !Guid.TryParseExact(page.SnapshotId, "N", out _) ||
            page.NextCursor != null && !Guid.TryParseExact(page.NextCursor, "N", out _) ||
            page.SkippedBranches < 0 || page.SkippedBranches > page.Visited ||
            page.Visited is < 1 or > VisualTally.Limit || page.Scanned != page.Visited ||
            page.Matched < 0 || page.Matched > page.Visited || page.Nodes == null ||
            page.Nodes.Count > page.Matched || page.Nodes.Count > (query.PageSize ?? 64) ||
            page.NextCursor != null && page.Nodes.Count == 0) return false;
        int previous = -1;
        foreach (var node in page.Nodes)
        {
            if (node == null || node.Index <= previous || node.Index >= page.Visited ||
                node.ElementId != null || node.Name?.Length > 128 || node.Type is not { Length: > 0 and <= 128 } ||
                node.Depth < 0 || node.Depth > node.Index || node.ChildCount is < 0 or > VisualTally.Limit ||
                (node.ParentIndex == null) != (node.Depth == 0) ||
                node.ParentIndex is int parent && (parent < 0 || parent >= node.Index) ||
                node.Relation is not { } link || link.Side is not ("Visual" or "Logical")) return false;
            previous = node.Index;
            if (link.Skipped != null && (link.Skipped is not ("Protected" or "Deferred" or "Unverified" or "Items") ||
                node.ChildCount != null || page.SkippedBranches == 0)) return false;
            if (link.Skipped == "Protected" && node.Name != null) return false;
            if (visual)
            {
                if (link.Side != "Visual" || link.Presence != null || link.OtherIndex != null ||
                    link.Skipped is not (null or "Protected" or "Items") || (node.Index == 0) != (node.Depth == 0))
                    return false;
                continue;
            }
            if (query.Cursor == null && (query.CompareVisual == true) != (link.Presence != null)) return false;
            if (link.Presence == null && link.Side != "Logical") return false;
            if ((link.Presence == "Both") != link.OtherIndex.HasValue ||
                link.OtherIndex is int other && (other < 0 || other >= page.Visited || other == node.Index) ||
                link.Presence is not (null or "Both" or "Unknown") && link.Presence != link.Side + "Only") return false;
        }
        return true;
    }
}

internal sealed record TreeEntry<T>(int? Parent, int Depth, string Type, string? Name, int Children,
    T Anchor, bool Addressable, TreeRelation? Relation = null) where T : class;

// One bounded projection per connection. Framework-specific identities stay in the
// process that owns them. Only returned nodes ever receive an address.
internal sealed class VisualPages<T> where T : class
{
    private readonly Dictionary<string, T> issued = new(StringComparer.Ordinal);
    private TreeQuery options = new();
    private string snapshot = "";
    private string rootKind = "";
    private string? cursor;
    private int[] matches = [];
    private int offset;
    private bool depthLimited;
    private int skippedBranches;

    internal IReadOnlyList<TreeEntry<T>> Entries { get; private set; } = [];
    internal IEnumerable<KeyValuePair<string, T>> Issued => issued;
    internal bool CanResume(string value) => value == cursor;
    internal T? Find(string id) => issued.GetValueOrDefault(id);
    internal void Forget(string id) => issued.Remove(id);

    internal void Clear()
    {
        Entries = [];
        matches = [];
        issued.Clear();
        cursor = null;
        offset = 0;
    }

    internal TreeResult Changed()
    {
        Clear();
        return TreeResult.Failure("TreeChanged");
    }

    internal TreeResult Start(TreeQuery query, string kind, IReadOnlyList<TreeEntry<T>> entries, int scanned)
    {
        Clear();
        if (entries.Count is 0 or > VisualTally.Limit ||
            entries.Any(e => e.Type.Length is 0 or > 128 || e.Name?.Length > 128))
            return TreeResult.Failure("TreeUnavailable");
        options = query;
        rootKind = kind;
        snapshot = Id();
        Entries = entries;
        depthLimited = entries.Any(e => query.Depth == e.Depth && e.Children > 0);
        skippedBranches = entries.Count(e => e.Relation?.Skipped != null);
        matches = Enumerable.Range(0, entries.Count)
            .Where(i => query.Filter == null || entries[i].Type == query.Filter).ToArray();
        return Next(scanned);
    }

    // Call only after verifying both the cursor and the current framework identities.
    internal TreeResult Next(int scanned)
    {
        int end = Math.Min(matches.Length, offset + (options.PageSize ?? 48));
        var nodes = new List<TreeNode>(end - offset);
        while (offset < end)
        {
            int i = matches[offset++];
            var entry = Entries[i];
            var id = entry.Addressable ? Id() : null;
            if (id != null) issued.Add(id, entry.Anchor);
            nodes.Add(new(i, entry.Parent, entry.Depth, entry.Type, id,
                options.Compact == true ? null : entry.Name,
                options.Compact == true || entry.Relation?.Skipped != null ? null : entry.Children, entry.Relation));
        }
        cursor = offset < matches.Length ? Id() : null;
        return new(new(snapshot, rootKind, scanned, Entries.Count, matches.Length, depthLimited, cursor, nodes,
            skippedBranches));
    }

    private static string Id() => Guid.NewGuid().ToString("N");
}
