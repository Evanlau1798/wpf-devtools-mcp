using System.Diagnostics;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> VisualTree(string targetId, CancellationToken cancellationToken,
        string? elementId = null, int? depth = null, string? filter = null, bool? compact = null,
        int? pageSize = null, string? cursor = null) =>
        Tree(targetId, elementId, new(depth, filter, compact, pageSize, cursor), false, cancellationToken);

    public Task<CallToolResult> LogicalTree(string targetId, CancellationToken cancellationToken,
        string? elementId = null, int? depth = null, string? filter = null, bool? compact = null,
        int? pageSize = null, string? cursor = null, bool? compareVisual = null) =>
        Tree(targetId, elementId, new(depth, filter, compact, pageSize, cursor, compareVisual), true, cancellationToken);

    private Task<CallToolResult> Tree(string targetId, string? elementId, TreeQuery query, bool logical,
        CancellationToken cancellationToken) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        if (!query.Valid(elementId, logical))
            return Failure("InvalidTreeQuery", "Use a current elementId, non-negative depth, short type filter " +
                "and pageSize 1-64. Send only targetId and cursor for a continuation.");
        var started = Stopwatch.GetTimestamp();
        if (logical && winSdk?.ContentTrees == true)
        {
            return await WithWinUiErrors(async limit =>
            {
                if (sdkElement is not { } item || query.Cursor == null && elementId != item.Id)
                    return WinUiError("StaleElement");
                var tree = await winSdk.Logical(item.Generation, query, limit);
                return Present("winui", tree);
            }, token, fromSdk: true);
        }
        if (logical && HasWinUi)
            return Failure("Unsupported", "Use a WinUI 3 SDK that advertises logicalTree and select by sdkName.");
        if (winSdk != null && winApp == null) return RequiresOfficial();

        if (winApp != null)
            return await WithWinUiErrors(async limit =>
            {
                var field = elementId != null && elementId == fieldId ? fieldPath : null;
                return Present("winui", await winApp.VisualTree(query, elementId, field, limit));
            }, token);
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var reply = await Exchange(logical ? "logical" : "tree", elementId, token, query);
        if (reply is not { Tree: { } result, Observation: null, Summary: null, Binding: null,
            Number: null, Runtime: null, Visuals: null }) throw new InvalidDataException();
        return Present("wpf", result);

        CallToolResult Present(string framework, TreeResult result)
        {
            if (result.Page is not { } page)
            {
                if (result.Error == "StaleTarget")
                {
                    Reset();
                    return Stale();
                }
                return result.Error switch
                {
                    "StaleElement" => Failure(result.Error, "Identify the intended element again before reading its subtree."),
                    "TreeChanged" or "StaleCursor" => Failure(result.Error, "Start a fresh tree. Do not join these pages."),
                    "TreeLimit" => Failure(result.Error, "The selection exceeds the tree limit. Narrow the request."),
                    "TreeUnavailable" => Failure(result.Error, "The tree could not be inspected. No nodes were returned."),
                    _ => throw new InvalidDataException()
                };
            }
            if (result.Error != null || page.Nodes.Count > 64 || page.Nodes.Count > page.Matched ||
                page.Visited is <= 0 or > VisualTally.Limit || page.Scanned < page.Visited ||
                page.SkippedBranches < 0 || page.SkippedBranches > page.Visited ||
                page.Matched > page.Visited || page.Nodes.Any(row => row == null ||
                    logical != (row.Relation != null) || logical && row.ElementId != null ||
                    row.Index < 0 || row.Index >= page.Visited || row.Type.Length is 0 or > 128 ||
                    row.Name?.Length > 128 || row.ElementId != null && !Guid.TryParseExact(row.ElementId, "N", out _)))
                throw new InvalidDataException();
            return Result(new
            {
                success = true, targetId, framework, source = logical && framework == "winui" ? "sdk" : null,
                page.SnapshotId, page.RootKind, page.Scanned,
                page.Visited, page.Matched, page.DepthLimited, page.Nodes, page.NextCursor,
                page.SkippedBranches, truncated = page.DepthLimited || page.NextCursor != null || page.SkippedBranches != 0,
                elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds
            });
        }
    }, TimeSpan.FromSeconds(20), cancellationToken);
}
