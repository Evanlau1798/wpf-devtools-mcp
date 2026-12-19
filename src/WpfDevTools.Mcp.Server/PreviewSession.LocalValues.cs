using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private (string Element, string Name, PropertySource Before)? localSelection;

    public Task<CallToolResult> SetLocalValue(string targetId, string elementId, string propertyName, string changeId,
        JsonElement expectedValue, JsonElement value, CancellationToken cancellationToken) =>
        ChangeLocal(targetId, elementId, new(propertyName, changeId, expectedValue, false, value), cancellationToken);

    public Task<CallToolResult> ClearLocalValue(string targetId, string elementId, string propertyName, string changeId,
        JsonElement expectedValue, CancellationToken cancellationToken) =>
        ChangeLocal(targetId, elementId, new(propertyName, changeId, expectedValue, true, null), cancellationToken);

    public Task<CallToolResult> OverrideStyleSetter(string targetId, string elementId, string propertyName,
        string changeId, JsonElement expectedValue, string action, CancellationToken cancellationToken,
        JsonElement? value = null) =>
        ChangeLocal(targetId, elementId, new(propertyName, changeId, expectedValue, false,
            value is { ValueKind: JsonValueKind.Null } ? null : value, action ?? ""), cancellationToken);

    private async Task<CallToolResult> ChangeLocal(string targetId, string elementId, PropertyChange change,
        CancellationToken cancellationToken)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (HasWinUi) return Failure("Unsupported", "WinUI cannot establish the original local property source.");
            if (localSelection is not { } previous || previous.Before.ChangeId != change.ChangeId ||
                previous.Name != change.PropertyName || previous.Element != elementId)
                return Failure("StaleChange", "Read the same property first. The latest changeId can be used once.");
            localSelection = null;
            if (!LocalValues.Allows(previous.Before, change.StyleAction) ||
                change.StyleAction != null && change.StyleAction != previous.Before.StyleAction)
                return Failure("StaleChange", "Use only the styleAction offered by the latest property read.");
            if (!change.Valid()) return Failure("InvalidPropertyValue", "Match the observed type. Thickness uses four finite numbers in left, top, right, bottom order.");
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }

            bindingUpdate = null;
            modelEdit = null;
            sent = true;
            var reply = await Exchange("changeProperty", elementId, token, change: change);
            if (reply is not { Changed: { } data, Observation: null, Summary: null, Binding: null,
                Number: null, Runtime: null } || !data.Valid(change, previous.Before)) throw new InvalidDataException();

            if (data.After is not { } after)
                return verified = Failure(data.Status, data.Status switch
                {
                    "StaleChange" => "The element, source or expected value changed, or this observation expired.",
                    "NoLocalValue" => "This property had no local value to clear.",
                    "InvalidPropertyValue" => "Use a valid value of the reported type, including the exact expected value.",
                    _ => Uncertain
                });

            return verified = Result(new
            {
                success = true, targetId, elementId, change.PropertyName, previous.Before.PropertyType,
                after.Owner, after.BaseSource, after.ValueState, after.Value, after.IsExpression,
                after.IsAnimated, after.IsCoerced, after.IsCurrent, change.StyleAction,
                next = "Immediate readback only. Check layout and other effects separately. Never auto-retry or undo."
            });
        }, TimeSpan.FromSeconds(20), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Failure("ChangeInterrupted", Uncertain) : result;
    }

    private const string Uncertain =
        "The application may have changed. Inspect it independently. Never retry or restore automatically.";
}
