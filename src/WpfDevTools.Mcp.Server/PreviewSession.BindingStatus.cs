using System.IO;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfBindingStatuses;
    private bool wpfBindingParts;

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
        if (!wpfBindingStatuses || HasWinUi)
            return Failure("Unsupported", "Use a WPF .NET 10 Inspector with watchBindingStatus.");
        if (request.BindingPartId != null && !wpfBindingParts)
            return Failure("Unsupported", "Use a matching WPF .NET 10 Inspector with watchBindingPart.");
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
            "WatchUnavailable" when request.BindingPartId != null =>
                "Run get_bindings for this element and property again. Use a current bindingPartId from parts.",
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
