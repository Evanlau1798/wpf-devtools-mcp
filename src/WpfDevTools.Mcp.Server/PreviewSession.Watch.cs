using System.IO;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfWatches;
    private bool wpfBooleanWatches;
    private bool wpfVisibilityWatches;

    private static bool ValidWatchCapabilities(InspectionResponse reply) =>
        (reply.BooleanWatches == null || reply.BooleanWatches == true && reply.PropertyWatches == true) &&
        (reply.VisibilityWatches == null || reply.VisibilityWatches == true && reply.PropertyWatches == true);

    private string[] WatchCapabilities(InspectionResponse reply, string[] capabilities)
    {
        wpfBooleanWatches = reply.BooleanWatches == true;
        if (wpfBooleanWatches) capabilities = [.. capabilities, "watchBooleanChanges"];
        wpfVisibilityWatches = reply.VisibilityWatches == true;
        if (wpfVisibilityWatches) capabilities = [.. capabilities, "watchVisibilityChanges"];
        return capabilities;
    }

    public Task<CallToolResult> WatchProperty(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken, string action = "start", string? subscriptionId = null,
        long afterSequence = 0, McpServer? server = null) =>
        Subscription(action, afterSequence, "notifications/wpf-devtools/changes", server, cancellationToken,
            (operation, cursor, token) => Watch(targetId, elementId, propertyName, subscriptionId, operation, cursor, token));

    private async Task<CallToolResult> Watch(string targetId, string elementId, string propertyName,
        string? subscriptionId, string operation, long cursor, CancellationToken token)
    {
        if (targetId != address) return Stale();
        var request = new WatchRequest(propertyName, operation, subscriptionId, cursor);
        if (!request.Valid())
            return Failure("InvalidWatch", "Use a listed property. Start without a subscription. Read or stop with its ID and a nonnegative cursor.");
        if (request.IsBoolean && !(HasWinUi ? winSdk?.BooleanWatches == true : wpfBooleanWatches))
            return Failure("Unsupported", "Use a provider with watchBooleanChanges.");
        if (request.IsVisibility && !(HasWinUi ? winSdk?.VisibilityWatches == true : wpfVisibilityWatches))
            return Failure("Unsupported", "Use a provider with watchVisibilityChanges.");
        if (HasWinUi)
        {
            if (winSdk?.PropertyWatches != true)
                return Failure("Unsupported", "Use a WinUI SDK with watchDpChanges and select sdkName.");
            return await WithWinUiErrors(async limit =>
            {
                if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
                return Report(await winSdk.Watch(item.Generation, request, limit), "sdk");
            }, token, fromSdk: true);
        }
        if (!wpfWatches) return Failure("Unsupported", "Use an Inspector with watchDpChanges.");
        if (!ModelPages.Key(elementId)) return Failure("InvalidElement", "Use a current element ID.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var response = await Exchange("watchProperty", elementId, token, watch: request);
        if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
            throw new InvalidDataException();
        return Report(response.History!, "inspector");

        CallToolResult Report(WatchReply reply, string source)
        {
            if (!reply.Valid(request, winUi: source == "sdk")) throw new InvalidDataException();
            if (reply.Changes == null) return Failure(reply.Status, reply.Status switch
            {
                "WatchActive" => "Stop the active subscription or wait for expiry.",
                "InvalidSequence" => "Use the previous lastSequence or zero.",
                "WatchUnavailable" => "The selected instance cannot report that property.",
                _ => "The element or subscription is no longer current. Select and start again."
            });
#if LOCAL_HTTP
            Observe(false, reply.Status, reply.SubscriptionId!,
                (action, ct) => Watch(targetId, elementId, propertyName, reply.SubscriptionId, action, 0, ct));
#endif
            return Result(new
            {
                success = true, source, targetId, elementId, propertyName, reply.Status, reply.SubscriptionId,
                initial = reply.Initial!.Value.JsonValue(request.IsBoolean),
                reply.ElapsedMs, lifetimeMs = WatchHistory.Lifetime, capacity = WatchHistory.Capacity,
                reply.LastSequence, reply.Missed,
                changes = reply.Changes.Select(change =>
                    new { change.Sequence, change.ElapsedMs, value = change.Value.JsonValue(request.IsBoolean) }).ToArray()
            });
        }
    }
}
