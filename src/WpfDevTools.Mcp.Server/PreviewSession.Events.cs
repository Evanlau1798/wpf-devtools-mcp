using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfEvents;

    public Task<CallToolResult> Handlers(string targetId, string elementId, string eventName,
        CancellationToken cancellationToken, string? ownerType = null) =>
        Events(targetId, elementId, new(eventName, ownerType, null), cancellationToken);

    public Task<CallToolResult> Raise(string targetId, string elementId, string eventName, string dispatchId,
        CancellationToken cancellationToken, string? ownerType = null) =>
        Events(targetId, elementId, new(eventName, ownerType, dispatchId ?? ""), cancellationToken);

    private async Task<CallToolResult> Events(string targetId, string elementId, RoutedQuery query,
        CancellationToken cancellation)
    {
        bool sent = false;
        bool raise = query.DispatchId != null;
        string method = raise ? "raiseEvent" : "eventHandlers";
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (HasWinUi || !wpfEvents)
                return Failure("Unsupported", "Use a WPF Inspector with routedEvents.");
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
        }, TimeSpan.FromSeconds(10), cancellation);
        return raise && sent && !ReferenceEquals(result, verified) ? Interrupted() : result;

        static CallToolResult Interrupted() => Failure("DispatchInterrupted",
            "Application handlers may already have run. Verify their effects. Never auto-retry.");
    }
}
