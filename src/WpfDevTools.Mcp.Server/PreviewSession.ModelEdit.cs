using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private (string Element, string Property, string Key, string Type)? modelEdit;

    public async Task<CallToolResult> ModifyViewModel(string targetId, string elementId, string propertyName,
        string writeId, JsonElement expectedValue, JsonElement value, CancellationToken cancellationToken)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (modelEdit is not { } pending || pending.Key != writeId ||
                pending.Element != elementId || pending.Property != propertyName)
                return Failure("StaleWrite", "Use only the latest observation. Never repeat a write.");
            modelEdit = null;
            var request = new ModelEditRequest(writeId, propertyName, expectedValue, value);
            if (!request.Valid(pending.Type))
                return Failure("InvalidModelValue", "Match the observed Boolean, Int32 or tagged Decimal type.");

            async Task<CallToolResult> Apply(CancellationToken limit)
            {
                ModelEditResult change;
                if (HasWinUi)
                {
                    if (winSdk == null || sdkElement is not { } selection || selection.Id != elementId)
                        return WinUiError("StaleElement");
                    sent = true;
                    change = await winSdk.EditModelProperty(selection.Generation, request, limit);
                }
                else
                {
                    if (pipe == null || selected?.IsCurrent() != true)
                    {
                        Reset();
                        return Stale();
                    }
                    sent = true;
                    var reply = await Exchange("editModelProperty", elementId, limit, edit: request);
                    if (reply is not { Edited: { } data, Observation: null, Summary: null, Binding: null,
                        Number: null, Runtime: null } || !data.Valid(request)) throw new InvalidDataException();
                    change = data;
                }
                bool matched = change.Status == "Matched";
                return verified = Result(new
                {
                    success = matched, targetId, elementId, propertyName, framework = HasWinUi ? "winui" : "wpf",
                    source = HasWinUi ? "sdk" : "inspector", code = matched ? null : change.Status, change.Status,
                    setter = change.Setter(), businessVersion = "Unknown",
                    next = matched ? "Readback matched. Verify notifications and UI independently." :
                        "Inspect the target. Application code may have changed data. Do not retry or roll back automatically."
                }, !matched);
            }
            return HasWinUi ? await WithWinUiErrors(Apply, token, fromSdk: true) : await Apply(token);
        }, TimeSpan.FromSeconds(20), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Result(new
        {
            success = false, code = "WriteInterrupted", status = "WriteInterrupted", setter = "Unknown",
            businessVersion = "Unknown", next = "The setter may have run. Verify the app. Never retry automatically."
        }, true) : result;
    }
}
