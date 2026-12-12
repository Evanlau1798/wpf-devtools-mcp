using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private (string Element, string Property, ModelReadOffer Offer)? modelRead;

    public async Task<CallToolResult> ReadModelProperty(string targetId, string elementId, string propertyName,
        string readId, CancellationToken cancellationToken)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (modelRead is not { } pending || pending.Offer.ReadId != readId ||
                pending.Element != elementId || pending.Property != propertyName)
                return Failure("StaleRead", "Use the latest exact property selection once.");
            modelRead = null;
            var request = new ModelReadRequest(readId, propertyName);
            async Task<CallToolResult> Read(CancellationToken limit)
            {
                ModelReading reading;
                if (HasWinUi)
                {
                    if (winSdk == null || sdkElement is not { } selection || selection.Id != elementId)
                        return WinUiError("StaleElement");
                    sent = true;
                    reading = await winSdk.ReadModelProperty(selection.Generation, request, limit);
                    if (reading.Error is "StaleElement" or "ReadInterrupted") sdkElement = null;
                }
                else
                {
                    if (pipe == null || selected?.IsCurrent() != true)
                    {
                        Reset();
                        return Stale();
                    }
                    sent = true;
                    var reply = await Exchange("readModelProperty", elementId, limit, read: request);
                    if (reply is not { Reading: { } data, Observation: null, Summary: null, Binding: null,
                        Number: null, Runtime: null } || !data.Valid(request)) throw new InvalidDataException();
                    reading = data;
                }
                if (reading.Error is { } error)
                    return verified = error switch
                    {
                        "ReadInterrupted" => Interrupted(),
                        "GetterFailed" => Failure(error, "The application getter failed. Do not retry."),
                        _ => Failure(error, "The selection is no longer current. No value was returned.")
                    };
                if (reading.Integer.HasValue != (pending.Offer.PropertyType == "Int32"))
                    throw new InvalidDataException();
                return verified = Result(new
                {
                    success = true, targetId, elementId, propertyName, pending.Offer.PropertyType,
                    framework = HasWinUi ? "winui" : "wpf", source = HasWinUi ? "sdk" : "inspector",
                    sourceEvaluated = true, value = (object?)reading.Integer ?? reading.Boolean
                });
            }
            return HasWinUi ? await WithWinUiErrors(Read, token, fromSdk: true) : await Read(token);
        }, TimeSpan.FromSeconds(20), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Interrupted() : result;

        static CallToolResult Interrupted() => Failure("ReadInterrupted",
            "The getter may have run. No value was verified. Do not retry.");
    }
}
