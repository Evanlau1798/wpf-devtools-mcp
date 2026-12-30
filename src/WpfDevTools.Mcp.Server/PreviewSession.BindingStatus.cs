using System.IO;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfBindingStatuses;
    private bool wpfBindingParts;

    internal static bool ValidWpf8Hello(InspectionResponse reply) =>
        reply == InspectionProtocol.Wpf8Hello(reply.TargetId,
            reply.Mode == InspectionProtocol.Wpf8LaunchMode, reply.ReusedExistingHost,
            reply.CatalogBindings == true, reply.BooleanWatches == true, reply.CatalogProperties == true,
            reply.PassiveSummaries == true, reply.WindowTitles == true, reply.PassiveEvents == true,
            reply.VisibilityWatches == true, reply.SynchronousBindingStatusWatches == true);

    internal static bool ValidBindingWatchCapabilities(InspectionResponse reply, bool limited) =>
        reply.BindingStatuses == null && (limited
            ? reply.BindingStatusWatches == null && reply.BindingPartWatches == null &&
                reply.SynchronousBindingStatusWatches != false
            : reply.SynchronousBindingStatusWatches == null && reply.BindingStatusWatches != false &&
                (reply.BindingPartWatches == null || reply.BindingPartWatches == true && reply.BindingStatusWatches == true));

    internal static string? BindingStatusCapability(InspectionResponse reply, bool limited, bool localHttp) => limited
        ? reply.SynchronousBindingStatusWatches == true && !localHttp ? "watchSynchronousBindingStatus" : null
        : reply.BindingStatusWatches == true ? "watchBindingStatus" : null;

    private string[] BindingWatchCapabilities(InspectionResponse reply, string[] capabilities)
    {
        var capability = BindingStatusCapability(reply, wpf8, IsLocalHttp);
        wpfBindingStatuses = capability != null;
        if (capability != null) capabilities = [.. capabilities, capability];
        wpfBindingParts = reply.BindingPartWatches == true;
        if (wpfBindingParts) capabilities = [.. capabilities, "watchBindingPart"];
        return capabilities;
    }

    internal static bool ValidBindingStatusReply(InspectionResponse response, WatchRequest request, bool synchronousOnly) =>
        response.BindingStatuses is { } page && page.Valid(request, synchronousOnly) &&
        response == new InspectionResponse(response.Id, response.TargetId, BindingStatuses: page);

    private void ValidatePartOffers(string? element, PropertyQuery query, BindingScan scan)
    {
        if (!scan.Bindings.Any(b => b.Parts.Any(p => p.BindingPartId != null))) return;
        if (!wpfBindingParts || element == null || query.PropertyName == null || query.Recursive ||
            scan is not { Visited: 1, CheckedProperties: 1, SkippedBranches: 0, UnresolvedExpressions: 0,
                Validation: null, Update: null, Bindings: [{ Location: "" } binding] } ||
            query.PropertyName != binding.PropertyName && query.PropertyName != binding.QualifiedProperty &&
                query.PropertyName != binding.Owner + "." + binding.PropertyName)
            throw new InvalidDataException();
        var parts = scan.Bindings[0].Parts;
        if (parts[0] is not { Kind: "MultiBinding" or "PriorityBinding", ParentIndex: null, BindingPartId: null })
            throw new InvalidDataException();
        var ids = new HashSet<string>();
        foreach (var part in parts.Skip(1))
            if (part is not { Kind: "Binding", ParentIndex: 0, BindingPartId: { } key } ||
                !ModelPages.Key(key) || !ids.Add(key)) throw new InvalidDataException();
    }

    public Task<CallToolResult> WatchBindingStatus(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken, string action = "start", string? subscriptionId = null,
        long afterSequence = 0, McpServer? server = null, string? bindingPartId = null) =>
        Subscription(action, afterSequence, "notifications/wpf-devtools/bindingStatus", server, cancellationToken,
            (operation, cursor, token) => ReadBindingStatus(targetId, elementId,
                new(propertyName, operation, subscriptionId, cursor, bindingPartId), token));

    private async Task<CallToolResult> ReadBindingStatus(string targetId, string elementId,
        WatchRequest request, CancellationToken token)
    {
        if (targetId != address) return Stale();
        if (!BindingHistory.Available(request))
            return Failure("InvalidWatch", "Start a named property without a subscription. Read or stop with its ID and a nonnegative cursor.");
        if (!wpfBindingStatuses || HasWinUi)
            return Failure("Unsupported", "Use STDIO with watchBindingStatus or watchSynchronousBindingStatus.");
        if (request.BindingPartId != null && !wpfBindingParts)
            return Failure("Unsupported", "Use a matching WPF .NET 10 Inspector with watchBindingPart.");
        if (!ModelPages.Key(elementId)) return Failure("InvalidElement", "Use a current element ID.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var response = await Exchange("watchBinding", elementId, token, watch: request);
        if (!ValidBindingStatusReply(response, request, synchronousOnly: wpf8)) throw new InvalidDataException();
        var page = response.BindingStatuses!;
        if (page.Changes == null) return Failure(page.Status, page.Status switch
        {
            "WatchActive" => "Stop the active binding subscription or wait for expiry.",
            "InvalidSequence" => "Use the previous lastSequence or zero.",
            "AmbiguousProperty" => "Use a qualified property such as FrameworkElement.Width from get_bindings.",
            "WatchUnavailable" when request.BindingPartId != null =>
                "Run get_bindings for this element and property again. Use a current bindingPartId from parts.",
            "WatchUnavailable" when wpf8 => "Select one visible element with a local synchronous Binding on a catalog property. " +
                "Use get_bindings for its name and current status.",
            "WatchUnavailable" => "Select a visible element with a local Binding. Check its name with get_bindings. " +
                "For IsAsync, use a matching current Inspector.",
            _ => "The element, binding or subscription is no longer current. Select and start again."
        });
        return Result(new
        {
            success = true, source = "inspector", targetId, elementId, page.PropertyName, page.Status,
            page.SubscriptionId, page.Initial, page.InitialUsingFallback, page.Current, page.CurrentUsingFallback,
            page.ElapsedMs, lifetimeMs = WatchHistory.Lifetime, capacity = WatchHistory.Capacity,
            page.LastSequence, page.Missed, page.Changes, page.BindingPartId, page.PartIndex
        });
    }
}
