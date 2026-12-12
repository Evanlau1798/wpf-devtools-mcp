using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private static CallToolResult InvalidDuration() =>
        Failure("InvalidDuration", "Use 1 to 30000 milliseconds, or 0 to clear this outline.");

    public Task<CallToolResult> Highlight(string targetId, string elementId, CancellationToken cancellationToken,
        int duration = 2000) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        if (HasWinUi)
        {
            if (winSdk?.NamedElements != true)
                return Failure("Unsupported", "Use a WinUI SDK provider with highlightElement.");
            if (duration is < 0 or > InspectionProtocol.MaxHighlightMilliseconds)
                return InvalidDuration();
            return await WithWinUiErrors(async cancellation =>
            {
                if (sdkElement is not { } active || active.Id != elementId)
                    return WinUiError("StaleElement");
                var response = await winSdk.Highlight(active.Generation, duration, cancellation);
                if (response.Error == "HighlightUnavailable")
                    return Failure(response.Error, "Use a visible, laid out element with an empty child visual slot.");
                if (response.Error != null)
                {
                    sdkElement = null;
                    return WinUiError(response.Error);
                }
                return Result(new { success = true, targetId, elementId, source = "sdk", response.Status, duration });
            }, token, fromSdk: true);
        }
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        if (elementId is not { Length: 32 } || !Guid.TryParseExact(elementId, "N", out _))
            return Failure("InvalidElement", "Use the current WPF element ID.");
        if (duration is < 0 or > InspectionProtocol.MaxHighlightMilliseconds)
            return InvalidDuration();

        var reply = await Exchange("highlight", elementId, token, highlightMilliseconds: duration);
        if (reply is not { Highlight: { } status, Runtime: null, Observation: null, Summary: null,
            Binding: null, Number: null }) throw new InvalidDataException();
        return status switch
        {
            "Added" when duration > 0 => Result(new { success = true, targetId, elementId, status, duration }),
            "Cleared" or "Inactive" when duration == 0 =>
                Result(new { success = true, targetId, elementId, status, duration }),
            "StaleElement" => Failure(status, "Reselect the intended element in the current window."),
            "HighlightUnavailable" => Failure(status, "Choose a visible WPF element with a valid layout and adorner layer."),
            _ => throw new InvalidDataException()
        };
    }, TimeSpan.FromSeconds(8), cancellationToken);
}
