using ModelContextProtocol.Protocol;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private sealed record ValidationSelection(string Id, string Key, long Generation);
    private ValidationSelection? validationSelection;

    private static CallToolResult RequiresValidation() =>
        Failure("Unsupported", "This WinUI window did not advertise customValidation.");

    private async Task<CallToolResult> SelectValidation(string targetId, string key, CancellationToken token)
    {
        if (winSdk?.CustomValidation != true) return RequiresValidation();
        var response = await winSdk.Select(key, token);
        if (response.Error is { } error) return WinUiError(error);
        var elementId = Guid.NewGuid().ToString("N");
        validationSelection = new(elementId, key, response.Generation!.Value);
        return Result(new { success = true, targetId, elementId, source = "sdk" });
    }

    private async Task<CallToolResult> WinUiValidationErrors(string targetId, string? elementId, CancellationToken token)
    {
        if (winSdk?.CustomValidation != true) return RequiresValidation();
        if (elementId != null && elementId != validationSelection?.Id) return WinUiError("StaleElement");
        var selectedField = elementId == null ? null : validationSelection;
        var response = await winSdk.Validation(selectedField?.Key, selectedField?.Generation, token);
        if (response.Error == "ValidationLimit")
            return Failure("ValidationLimit", "Too many validation issues or realized nodes. No partial data was returned.");
        if (response.Error != null)
        {
            validationSelection = null;
            return WinUiError(response.Error);
        }
        var snapshot = response.Validation!;
        return Result(new
        {
            success = true, targetId, elementId, framework = "winui", source = "sdk",
            scope = elementId == null ? "window" : "field", coverage = "registeredTextBoxes",
            snapshot.Generation, snapshot.Revision, snapshot.State, snapshot.Registered,
            snapshot.Unregistered, snapshot.ProtectedBranches, snapshot.Errors
        });
    }
}
