using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfInvalidation;

    public async Task<CallToolResult> InvalidateLayout(string targetId, CancellationToken cancellationToken,
        string? elementId = null)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (HasWinUi)
            {
                if (winSdk?.LayoutInvalidation != true)
                    return Failure("Unsupported", "Use a WinUI SDK with invalidateLayout.");
                if (elementId == null)
                    return Failure("InvalidElement", "Select the WinUI element using sdkName.");
                return await WithWinUiErrors(async limit =>
                {
                    if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
                    sent = true;
                    var reply = await winSdk.InvalidateLayout(item.Generation, limit);
                    return verified = Report(reply.Error ?? reply.Status, "sdk");
                }, token, fromSdk: true);
            }
            if (!wpfInvalidation) return Failure("Unsupported", "Use a WPF Inspector with invalidateLayout.");
            if (elementId != null && !ModelPages.Key(elementId))
                return Failure("InvalidElement", "Use the current WPF element ID.");
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            sent = true;
            var response = await Exchange("invalidateLayout", elementId, token);
            if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
                throw new InvalidDataException();
            return verified = Report(response.Invalidation, "inspector");
        }, TimeSpan.FromSeconds(10), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Failure("LayoutInterrupted",
            "Layout may already be invalid. Check it independently. Never auto-retry.") : result;

        CallToolResult Report(string? status, string source) => status switch
        {
            "StaleElement" => Failure(status, "Select a fresh visible element."),
            "Requested" => Result(new
            {
                success = true, targetId, elementId, source, status,
                next = "Wait for normal layout and verify with get_layout_info. The request may be coalesced."
            }),
            _ => throw new InvalidDataException()
        };
    }
}
