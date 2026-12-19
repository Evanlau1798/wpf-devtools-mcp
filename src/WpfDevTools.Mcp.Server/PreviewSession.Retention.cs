using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfRetention;
    private bool wpfRows;

    public Task<CallToolResult> FindBindingLeaks(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken, string action = "start", string? observationId = null,
        int threshold = 100, int? processId = null, bool sampleRows = false) => ExecuteAsync(async token =>
    {
        if (targetId != address) return Stale();
        var request = new RetentionRequest(action, propertyName, threshold, observationId);
        if (!request.Valid())
            return Failure("InvalidObservation", "Use Width, Height or Opacity and a threshold of 1–512. " +
                "Start without observationId. Read or stop with its ID and original threshold.");
        if (sampleRows && (HasWinUi ? winSdk?.BindingRows != true : !wpfRows))
            return Failure("Unsupported", "Row sampling requires a provider with bindingRows.");
        if (HasWinUi)
        {
            if (winSdk?.BindingRetention != true)
                return Failure("Unsupported", "Use a WinUI SDK with bindingRetention and select sdkName.");
            if (processId.HasValue && winSdk.Window.Owner.Id != processId) return Stale();
            return await WithWinUiErrors(async limit =>
            {
                if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
                return Report(await winSdk.Observe(item.Generation, request, limit, sampleRows), "sdk");
            }, token, fromSdk: true);
        }
        if (!wpfRetention)
            return Failure("Unsupported", "Use a provider with bindingRetention.");
        if (processId.HasValue && selected?.Owner.Id != processId) return Stale();
        if (!ModelPages.Key(elementId)) return Failure("InvalidElement", "Use a current element ID.");
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        var response = await Exchange(sampleRows ? "rowRetention" : "retention", elementId, token, retention: request);
        if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
            throw new InvalidDataException();
        return Report(response.Retention!, "inspector");

        CallToolResult Report(RetentionReply reply, string source)
        {
            if (!reply.Valid(request)) throw new InvalidDataException();
            if (reply.Evidence == null) return Failure(reply.Status, reply.Status switch
            {
                "ObservationActive" => "Stop the active observation or wait for expiry.",
                "RetentionUnavailable" => "Select an existing local binding with a reference-type data item.",
                _ => "Recheck the selection, observation ID, property and threshold."
            });
            if (sampleRows) return Result(new
            {
                success = true, source, targetId, elementId, propertyName, threshold, reply.ObservationId,
                reply.Status, reply.Evidence, countsAreLowerBounds = true, provesLeak = false,
                lifetimeMs = RetentionRequest.Lifetime, capacity = RetentionRequest.Capacity,
                sampling = "explicitRows"
            });
            return Result(new
            {
                success = true, source, targetId, elementId, propertyName, threshold, reply.ObservationId,
                reply.Status, reply.Evidence, countsAreLowerBounds = true, provesLeak = false,
                lifetimeMs = RetentionRequest.Lifetime, capacity = RetentionRequest.Capacity,
                samplePeriodMs = RetentionRequest.Period
            });
        }
    }, TimeSpan.FromSeconds(10), cancellationToken);
}
