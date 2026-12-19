using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfScroll, wpfNestedScroll;

    public async Task<CallToolResult> ScrollToElement(string targetId, string elementId,
        CancellationToken cancellationToken, bool nested = false)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (nested && (HasWinUi ? winSdk?.NestedScrolling != true : !wpfNestedScroll))
                return Failure("Unsupported", "Use nested only with a WPF Inspector or WinUI SDK advertising nestedScroll.");
            if (HasWinUi)
            {
                if (winSdk?.Scrolling != true)
                    return Failure("Unsupported", "Use a WinUI SDK with scrollToElement and select sdkName.");
                return await WithWinUiErrors(async limit =>
                {
                    if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
                    sent = true;
                    return verified = Report(await winSdk.Scroll(item.Generation, limit, nested), "sdk");
                }, token, fromSdk: true);
            }
            if (!wpfScroll) return Failure("Unsupported", "Use a WPF Inspector with scrollToElement.");
            if (!ModelPages.Key(elementId))
                return Failure("InvalidElement", "Use the current WPF element ID.");
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            sent = true;
            var response = await Exchange(nested ? "nestedScroll" : "scroll", elementId, token);
            if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
                throw new InvalidDataException();
            return verified = Report(response.Scroll!, "inspector");
        }, TimeSpan.FromSeconds(10), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Failure("ScrollInterrupted",
            "Scrolling may already have begun. Check it independently. Never auto-retry.") : result;

        CallToolResult Report(ScrollReport data, string source)
        {
            if (!data.Valid(nested)) throw new InvalidDataException();
            return data.Status switch
            {
                "AlreadyVisible" or "Scrolled" => Result(new
                {
                    success = true, targetId, elementId, source, data.Status, data.Before, data.After,
                    scope = nested ? "nestedScrollViewports" : "scrollViewport", occlusion = "unknown"
                }),
                "StaleElement" => Failure(data.Status, "Select the element again. No scroll was requested."),
                "ScrollUnavailable" => Failure(data.Status, nested
                    ? "Choose a realized element fitting exactly two supported viewports."
                    : "Choose a realized element that fits inside a single supported viewport."),
                "ScrollNotConfirmed" => Failure(data.Status, "The request was made but movement into view was not confirmed. Check the layout. Never auto-retry."),
                _ => Failure("ScrollInterrupted", "The element or its data changed, or scrolling was interrupted. Inspect the outcome. Never auto-retry.")
            };
        }
    }
}
