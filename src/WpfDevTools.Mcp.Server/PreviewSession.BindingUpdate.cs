using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private (string Element, string Name, BindingDirections Keys)? bindingUpdate;

    private void RememberDirections(string? element, PropertyQuery query, BindingScan scan)
    {
        if (scan.Update is not { } update) return;
        if (element == null || query.PropertyName == null || query.Recursive || scan.Validation != null ||
            scan is not { Visited: 1, CheckedProperties: 1, SkippedBranches: 0, UnresolvedExpressions: 0 } ||
            scan.Bindings is not [{ Location: "", Parts: [{ Kind: "Binding", Status: "Active" } part] } binding] ||
            query.PropertyName != binding.PropertyName && query.PropertyName != binding.QualifiedProperty &&
                query.PropertyName != binding.Owner + "." + binding.PropertyName ||
            !update.Valid(part.Mode is "Default" or "OneWay" or "TwoWay" or "OneTime",
                part.Mode is "Default" or "TwoWay" or "OneWayToSource"))
            throw new InvalidDataException();
        bindingUpdate = (element, query.PropertyName, update);
    }

    public async Task<CallToolResult> UpdateBinding(string targetId, string elementId, string propertyName,
        string direction, string updateId, CancellationToken cancellationToken)
    {
        bool sent = false;
        CallToolResult? verified = null;
        var result = await ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            var request = new BindingUpdateRequest(propertyName, direction, updateId);
            if (bindingUpdate is not { } pending || pending.Element != elementId || pending.Name != propertyName ||
                !pending.Keys.Offers(request))
                return Failure("StaleUpdate", "Use the matching direction ID from the latest exact binding query once.");
            bindingUpdate = null;
            modelEdit = null;
            if (HasWinUi)
            {
                return await WithWinUiErrors(async limit =>
                {
                    if (winSdk?.BindingUpdates != true || sdkElement is not { } selection || selection.Id != elementId)
                        return WinUiError("StaleElement");
                    sent = true;
                    var updated = await winSdk.UpdateBinding(selection.Generation, request, limit);
                    return verified = Report(updated);
                }, token, fromSdk: true);
            }
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            sent = true;
            var reply = await Exchange("updateBinding", elementId, token, update: request);
            if (reply is not { Updated: { } data, Observation: null, Summary: null, Binding: null,
                Number: null, Runtime: null } || !data.Valid(request, false)) throw new InvalidDataException();
            return verified = Report(data);
        }, TimeSpan.FromSeconds(20), cancellationToken);
        return sent && !ReferenceEquals(result, verified) ? Interrupted() : result;

        static CallToolResult Interrupted() => Failure("UpdateInterrupted",
            "The application may already have changed. Inspect the result independently. Never auto-retry.");

        CallToolResult Report(BindingUpdated data)
        {
            if (data.Invocation == "Unknown") return Interrupted();
            if (data.Invocation == "NotStarted")
                return Failure("StaleUpdate", "Binding observation expired or changed. No update was requested.");
            bool returned = data.Invocation == "Returned";
            bool failed = data.BindingStatus is "UpdateSourceError" or "UpdateTargetError" or "PathError";
            return Result(new
            {
                success = returned && !failed, targetId, elementId, propertyName, direction, data.Invocation,
                code = !returned ? "UpdateThrew" : failed ? "BindingUpdateError" : null,
                data.BindingStatus, data.HasValidationError,
                transfer = "Unknown", otherEffects = "Unknown", pendingValidation = "Unobserved",
                next = "Check both endpoints and validation independently. Other fields may have changed. Never auto-retry."
            }, !returned || failed);
        }
    }
}
