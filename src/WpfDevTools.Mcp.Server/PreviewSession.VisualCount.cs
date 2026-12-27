using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> VisualCount(string targetId, CancellationToken cancellationToken,
        string? elementId = null) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        if (elementId != null && (elementId.Length != 32 || !Guid.TryParseExact(elementId, "N", out _)))
            return Failure("InvalidElement", "Use a current elementId or omit it for the window.");
        if (winSdk != null && winApp == null) return RequiresOfficial();
        if (winApp != null)
            return await WithWinUiErrors(async limit =>
            {
                if (elementId != null && elementId != fieldId)
                {
                    var total = await winApp.CountTreeSelection(elementId, limit);
                    return total == null ? WinUiError("StaleElement") : Measured("winui", total.Value);
                }
                var count = await winApp.CountVisuals(elementId == null ? null : fieldPath, limit);
                return Measured("winui", count);
            }, token);

        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var reply = await Exchange("count", elementId, token);
        if (reply is not { Visuals: { } visuals, Observation: null, Summary: null,
            Binding: null, Number: null, Runtime: null }) throw new InvalidDataException();
        if (visuals is { Total: null, Error: "StaleTarget" } && elementId == null)
        {
            Reset();
            return Stale();
        }
        return visuals switch
        {
            { Total: null, Error: "TreeUnavailable" } => Failure("TreeUnavailable",
                "The control could not supply its visual children. No total is available."),
            { Total: null, Error: "TreeLimit" } => Failure("TreeLimit",
                wpf48 && !wpf48ButtonCount ? "The window exceeds 12000 nodes. This SDK supports whole windows only." :
                "The selected WPF tree exceeds 12000 nodes. Select a smaller subtree."),
            { Total: null, Error: "StaleElement" } when elementId != null =>
                Failure("StaleElement", "Identify the current element again."),
            { Total: > 0 and <= VisualTally.Limit, Error: null } => Measured("wpf", visuals.Total.Value),
            _ => throw new InvalidDataException()
        };

        CallToolResult Measured(string framework, int total) => Result(new
        {
            success = true, targetId, elementId, framework, total, rootIncluded = true, truncated = false,
            rootKind = elementId != null ? "element" : framework == "wpf" ? "wpf-window" : "winui-surface"
        });
    }, TimeSpan.FromSeconds(20), cancellationToken);
}
