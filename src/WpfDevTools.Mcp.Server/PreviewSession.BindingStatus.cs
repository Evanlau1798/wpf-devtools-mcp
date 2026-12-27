using System.IO;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfBindingStatuses;

    public Task<CallToolResult> WatchBindingStatus(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken, string action = "start", string? subscriptionId = null,
        long afterSequence = 0, McpServer? server = null) =>
        Subscription(action, afterSequence, "notifications/wpf-devtools/bindingStatus", server, cancellationToken,
            (operation, cursor, token) => ReadBindingStatus(targetId, elementId,
                new(propertyName, operation, subscriptionId, cursor), token));

    private async Task<CallToolResult> ReadBindingStatus(string targetId, string elementId,
        WatchRequest request, CancellationToken token)
    {
        if (targetId != address) return Stale();
        if (!wpfBindingStatuses || HasWinUi)
            return Failure("Unsupported", "Use a WPF .NET 10 Inspector with watchBindingStatus.");
        if (!BindingHistory.Available(request))
            return Failure("InvalidWatch", "Start a named property without a subscription. Read or stop with its ID and a nonnegative cursor.");
        if (!ModelPages.Key(elementId)) return Failure("InvalidElement", "Use a current element ID.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var response = await Exchange("watchBinding", elementId, token, watch: request);
        if (response.BindingStatuses is not { } page || !page.Valid(request) ||
            response != new InspectionResponse(response.Id, response.TargetId, BindingStatuses: page))
            throw new InvalidDataException();
        if (page.Changes == null) return Failure(page.Status, page.Status switch
        {
            "WatchActive" => "Stop the active binding subscription or wait for expiry.",
            "InvalidSequence" => "Use the previous lastSequence or zero.",
            "AmbiguousProperty" => "Use a qualified property such as FrameworkElement.Width from get_bindings.",
            "WatchUnavailable" => "Select a visible element with a local Binding. Check its name with get_bindings. " +
                "For IsAsync, use a matching current Inspector.",
            _ => "The element, binding or subscription is no longer current. Select and start again."
        });
        return Result(new
        {
            success = true, source = "inspector", targetId, elementId, page.PropertyName, page.Status,
            page.SubscriptionId, page.Initial, page.InitialUsingFallback, page.Current, page.CurrentUsingFallback,
            page.ElapsedMs, lifetimeMs = WatchHistory.Lifetime, capacity = WatchHistory.Capacity,
            page.LastSequence, page.Missed, page.Changes
        });
    }
}
