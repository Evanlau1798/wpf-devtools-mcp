namespace WpfDevTools.Inspector;

internal sealed record BindingDirections(string? ToTargetId, string? ToSourceId)
{
    internal static BindingDirections Create(bool target, bool source) =>
        new(target ? Guid.NewGuid().ToString("N") : null, source ? Guid.NewGuid().ToString("N") : null);

    internal bool Valid(bool target, bool source) => ToTargetId != ToSourceId &&
        (ToTargetId == null || target && ModelPages.Key(ToTargetId)) &&
        (ToSourceId == null || source && ModelPages.Key(ToSourceId));

    internal bool Offers(BindingUpdateRequest request) => request.Valid() &&
        (request.Direction == "toTarget" ? ToTargetId : ToSourceId) == request.UpdateId;
}

internal sealed record BindingUpdateRequest(string PropertyName, string Direction, string UpdateId)
{
    internal bool Valid() => PropertyName is { Length: > 0 and <= 512 } && !string.IsNullOrWhiteSpace(PropertyName) &&
        Direction is "toTarget" or "toSource" && ModelPages.Key(UpdateId);

    internal BindingUpdated Report(string invocation, string? status = null, bool? validation = null) =>
        new(this, invocation, status, validation);
}

internal sealed record BindingUpdated(BindingUpdateRequest Request, string Invocation,
    string? BindingStatus, bool? HasValidationError)
{
    internal bool Valid(BindingUpdateRequest request, bool winUi) => Request == request && Invocation switch
    {
        "NotStarted" or "Unknown" or "Threw" => BindingStatus == null && HasValidationError == null,
        "Returned" when winUi => BindingStatus == null && HasValidationError == null,
        "Returned" => HasValidationError != null &&
            BindingStatus is "Active" or "PathError" or "UpdateSourceError" or "UpdateTargetError",
        _ => false
    };
}
