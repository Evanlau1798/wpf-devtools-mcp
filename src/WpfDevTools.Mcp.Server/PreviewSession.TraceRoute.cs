using System.IO;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> TraceRoute(string targetId, string elementId, string eventName,
        CancellationToken cancellationToken, string? ownerType = null, string action = "start",
        string? subscriptionId = null, long afterSequence = 0, McpServer? server = null) =>
        Subscription(action, afterSequence, "notifications/wpf-devtools/visits", server, cancellationToken,
            (operation, cursor, token) => Trace(targetId, elementId, eventName, ownerType, subscriptionId, operation, cursor, token));

    private async Task<CallToolResult> Trace(string targetId, string elementId, string eventName, string? ownerType,
        string? subscriptionId, string operation, long cursor, CancellationToken token)
    {
        if (targetId != address) return Stale();
        var query = new RouteRequest(eventName, ownerType, operation, subscriptionId, cursor);
        if (!query.Valid())
            return Failure("InvalidTrace", "Start with an event name. Read or stop using the subscriptionId and a nonnegative cursor.");
        if (HasWinUi)
        {
            if (winSdk?.EventTracing != true || !query.SupportedBySdk())
                return Failure("Unsupported", "Use an SDK trace event name without an owner filter.");
            if (RouteRequest.FocusEvent(eventName) && !winSdk.FocusRoutes)
                return Failure("Unsupported", "Use a WinUI SDK with focusRoutes for GettingFocus and LosingFocus.");
            return await WithWinUiErrors(async limit =>
            {
                if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
                return Report(await winSdk.Trace(item.Generation, query, limit), true);
            }, token, fromSdk: true);
        }
        if (!wpfEvents) return Failure("Unsupported", "Use an Inspector with routedEvents or passiveEvents.");
        if (!ModelPages.Key(elementId)) return Failure("InvalidElement", "Use a current element ID.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var response = await Exchange("traceRoute", elementId, token, trace: query);
        if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
            throw new InvalidDataException();
        return Report(response.Route!, false);

        CallToolResult Report(RouteReply reply, bool sdk)
        {
            if (!reply.Valid(query, sdk)) throw new InvalidDataException();
            if (reply.Visits == null) return Failure(reply.Status, reply.Status switch
            {
                "TraceActive" => "Stop the active route subscription or wait for expiry.",
                "InvalidSequence" => "Use the previous lastSequence or zero.",
                "TraceUnavailable" => "The current instance cannot trace the requested route.",
                "AmbiguousEvent" => "Specify the full registering ownerType.",
                "UnknownEvent" => "Check the exact registered event name and owner.",
                _ => "Select a fresh instance and start a new route subscription."
            });
#if LOCAL_HTTP
            Observe(true, reply.Status, reply.SubscriptionId!,
                (action, ct) => Trace(targetId, elementId, eventName, ownerType, reply.SubscriptionId, action, 0, ct));
#endif
            return Result(new
            {
                success = true, source = sdk ? "sdk" : "inspector", targetId, elementId, eventName,
                reply.OwnerType, reply.Strategy, reply.Status, reply.SubscriptionId,
                reply.ElapsedMs, lifetimeMs = RouteLog.Lifetime, capacity = RouteLog.Capacity,
                reply.LastSequence, reply.Missed, reply.Visits
            });
        }
    }
}
