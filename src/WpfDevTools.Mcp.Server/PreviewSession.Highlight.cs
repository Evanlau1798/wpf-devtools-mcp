using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> Highlight(string targetId, string elementId, CancellationToken cancellationToken,
        int duration = 2000) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        if (HasWinUi)
            return Failure("Unsupported", "This WinUI connection cannot verify and clear an element outline.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        if (elementId is not { Length: 32 } || !Guid.TryParseExact(elementId, "N", out _))
            return Failure("InvalidElement", "Use the current WPF element ID.");
        if (duration is < 0 or > InspectionProtocol.MaxHighlightMilliseconds)
            return Failure("InvalidDuration", "Use 1 to 30000 milliseconds, or 0 to clear this outline.");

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
