using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;
using WpfDevTools.Mcp.Server.WinUI;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfEvents;

    internal static bool ValidEventReply(string method, InspectionResponse reply, bool passive) =>
        reply.RoutedEvents == null && reply.PassiveEvents == null &&
        (method == "traceRoute") == (reply.Route != null) &&
        (method is "eventHandlers" or "raiseEvent") == (reply.Events != null) &&
        (!passive || reply.Events?.DispatchId == null);

    public Task<CallToolResult> Handlers(string targetId, string elementId, string eventName,
        CancellationToken cancellationToken, string? ownerType = null, bool declarationOnly = false) =>
        Events(targetId, elementId, new(eventName, ownerType, null), cancellationToken, declarationOnly);

    public Task<CallToolResult> Raise(string targetId, string elementId, string eventName, string dispatchId,
        CancellationToken cancellationToken, string? ownerType = null) =>
        Events(targetId, elementId, new(eventName, ownerType, dispatchId ?? ""), cancellationToken);

    private Task<CallToolResult> WinAppEventDeclaration(string targetId, string elementId, RoutedQuery query,
        CancellationToken token)
    {
        if (winApp == null || query.DispatchId != null)
            return Task.FromResult(Failure("Unsupported", "Use declarationOnly on a WinApp TextBlock."));
        if (!query.Valid("eventHandlers") || !ModelPages.Key(elementId))
            return Task.FromResult(Failure("InvalidEvent", "Use an exact event name and current element ID."));
        const string owner = "Microsoft.UI.Xaml.UIElement";
        if (query.EventName != "BringIntoViewRequested" || query.OwnerType is not (null or owner))
            return Task.FromResult(Failure("UnknownEvent", "Use BringIntoViewRequested and omit ownerType or specify " + owner + "."));
        if (elementId != fieldId || fieldPath is not { } selected)
            return Task.FromResult(WinUiError("StaleElement"));
        return WithWinUiErrors(async limit =>
        {
            var attribute = await winApp.Declaration(elementId, selected,
                json => WinUiDeclaration.EventAttribute(json, selected), limit);
            if (attribute == null) return WinUiError("StaleElement");
            return Result(new
            {
                success = true, targetId, elementId, source = "winapp", scope = "eventDeclaration",
                query.EventName, ownerType = owner, attribute, complete = false,
                currentRegistration = "Unknown", invocation = "Unknown"
            });
        }, token);
    }

    private Task<CallToolResult> WinUiHandlers(string targetId, string elementId, RoutedQuery query,
        CancellationToken token)
    {
        if (query.DispatchId != null || winSdk?.RegisteredHandlers != true)
            return Task.FromResult(Failure("Unsupported", "Only WPF supports dispatch. For WinUI inspection use an SDK with registeredHandlers."));
        if (!query.Valid("eventHandlers") || !ModelPages.Key(elementId))
            return Task.FromResult(Failure("InvalidEvent", "Use an exact event name and current element ID."));
        const string owner = "Microsoft.UI.Xaml.UIElement";
        if (RouteRequest.FocusEvent(query.EventName) && !winSdk.FocusRoutes)
            return Task.FromResult(Failure("Unsupported", "Use a WinUI SDK with focusRoutes for GettingFocus and LosingFocus."));
        if (!RouteRequest.KnownEvent(query.EventName) || query.OwnerType is not (null or owner))
            return Task.FromResult(Failure("UnknownEvent", "Use a supported WinUI routed event and omit ownerType or specify " + owner + "."));
        return WithWinUiErrors(async limit =>
        {
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            var response = await winSdk.Registrations(item.Generation, query.EventName, limit);
            if (response.Error != null) return WinUiError(response.Error);
            return Result(new
            {
                success = true, targetId, elementId, source = "sdk", scope = "sdkRegistrations",
                query.EventName, ownerType = owner, handlers = response.HandlerEntries, complete = false,
                unavailable = new[] { "class", "otherInstance", "style", "template", "parentTemplate" }
            });
        }, token, fromSdk: true);
    }

    private async Task<CallToolResult> Events(string targetId, string elementId, RoutedQuery query,
        CancellationToken cancellation, bool declarationOnly = false)
    {
        bool sent = false;
        bool raise = query.DispatchId != null;
        string method = raise ? "raiseEvent" : "eventHandlers";
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (declarationOnly) return await WinAppEventDeclaration(targetId, elementId, query, token);
            if (HasWinUi) return await WinUiHandlers(targetId, elementId, query, token);
            if (raise && wpf8) return Failure("Unsupported", ".NET 8 supports observation only.");
            if (!wpfEvents)
                return Failure("Unsupported", "Use a WPF Inspector with routedEvents or passiveEvents.");
            if (!query.Valid(method) || !ModelPages.Key(elementId))
                return Failure("InvalidEvent", "Use the exact event name and a current element ID. Raise requires a dispatchId.");
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            sent = true;
            var response = await Exchange(method, elementId, token, routed: query);
            if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null,
                Events: { } report } || !report.Valid(query)) throw new InvalidDataException();
            return verified = report.Status switch
            {
                "Observed" => Result(new
                {
                    success = true, targetId, elementId, report.EventName, report.OwnerType, report.Strategy,
                    report.Handlers, report.Unavailable, complete = report.Unavailable!.Length == 0,
                    report.DispatchId
                }),
                "Raised" => Result(new
                {
                    success = true, targetId, elementId, query.EventName, report.Status, report.Handled,
                    synthetic = true
                }),
                "DispatchInterrupted" => Interrupted(),
                _ => Failure(report.Status, report.Status switch
                {
                    "StaleDispatch" => "Get a fresh inventory and use the exact same event, owner filter and element.",
                    "StaleElement" => "Select the current visible instance again.",
                    "AmbiguousEvent" => "Include ownerType using the full name of the registering type.",
                    "UnknownEvent" => "Check the event name and owner. Only registered routed events are supported.",
                    "HandlerLimit" => "Too many registrations or delegate invocations to list.",
                    _ => "The registration table is unavailable. Do not assume there are no handlers."
                })
            };
        }, TimeSpan.FromSeconds(declarationOnly ? 20 : 10), cancellation);
        return raise && sent && !ReferenceEquals(result, verified) ? Interrupted() : result;

        static CallToolResult Interrupted() => Failure("DispatchInterrupted",
            "Application handlers may already have run. Verify their effects. Never auto-retry.");
    }
}
