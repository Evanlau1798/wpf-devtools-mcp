using System.Diagnostics;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private (string Cursor, string Snapshot, long? SdkGeneration)? visualContinuation;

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
        bool sdkVisual = false;
        var sdkSelection = logical ? sdkElement : sdkVisualRow ?? sdkElement;
        if (!logical && HasWinUi)
        {
            if (query.Cursor is { } cursor)
            {
                if (visualContinuation is not { } pending || pending.Cursor != cursor)
                    return Present("winui", TreeResult.Failure("StaleCursor"));
                sdkVisual = pending.SdkGeneration != null;
                if (sdkVisual && sdkSelection?.Generation != pending.SdkGeneration)
                    return WinUiError("StaleElement");
            }
            else
            {
                sdkVisual = elementId != null && elementId == sdkSelection?.Id;
                if (sdkVisual && winSdk?.VisualSubtrees != true)
                    return Failure("Unsupported", "Use a WinUI 3 SDK that advertises visualSubtree.");
                if (!sdkVisual && winApp == null && winSdk?.VisualSubtrees == true)
                    return elementId != null ? WinUiError("StaleElement") :
                        Failure("Unsupported", "Select by sdkName and pass the current elementId for an SDK visual subtree.");
            }
        }
        if (logical && winSdk?.ContentTrees == true || sdkVisual)
        {
            return await WithWinUiErrors(async limit =>
            {
                if (sdkSelection is not { } item || query.Cursor == null && elementId != item.Id)
                    return WinUiError("StaleElement");
                var tree = await winSdk!.Tree(item.Generation, query, logical, limit);
                return logical ? Present("winui", tree) : VisualPage(tree, item.Generation);
            }, token, fromSdk: true);
        }
        if (logical && HasWinUi)
            return Failure("Unsupported", "Use a WinUI 3 SDK that advertises logicalTree and select by sdkName.");
        if (winSdk != null && winApp == null) return RequiresOfficial();

        if (winApp != null)
            return await WithWinUiErrors(async limit =>
            {
                var field = elementId != null && elementId == fieldId ? fieldPath : null;
                return VisualPage(await winApp.VisualTree(query, elementId, field, limit), null);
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

        CallToolResult VisualPage(TreeResult result, long? generation)
        {
            if (result.Page is { } page)
            {
                if (query.Cursor != null && visualContinuation?.Snapshot != page.SnapshotId)
                    throw new InvalidDataException();
                if (generation != null && query.Cursor == null) winApp?.ClearTree();
                visualContinuation = page.NextCursor is { } next ? (next, page.SnapshotId, generation) : null;
            }
            else if (query.Cursor != null) visualContinuation = null;
            return Present("winui", result);
        }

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
                    (logical || sdkVisual) != (row.Relation != null) || logical && row.ElementId != null ||
                    row.Index < 0 || row.Index >= page.Visited || row.Type.Length is 0 or > 128 ||
                    row.Name?.Length > 128 || row.ElementId != null && !Guid.TryParseExact(row.ElementId, "N", out _)))
                throw new InvalidDataException();
            return Result(new
            {
                success = true, targetId, framework, source = (logical || sdkVisual) && framework == "winui" ? "sdk" : null,
                page.SnapshotId, page.RootKind, page.Scanned,
                page.Visited, page.Matched, page.DepthLimited, page.Nodes, page.NextCursor,
                page.SkippedBranches, truncated = page.DepthLimited || page.NextCursor != null || page.SkippedBranches != 0,
                elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds
            });
        }
    }, TimeSpan.FromSeconds(20), cancellationToken);
}
