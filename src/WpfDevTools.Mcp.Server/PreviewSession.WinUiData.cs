using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private async Task<CallToolResult> SdkData(string targetId, string? elementId, string method, PropertyQuery query,
        CancellationToken token)
    {
        if (elementId == null || query.Recursive ||
            method == "bindings" && query.PropertyName == "Value" && winSdk?.BindingUpdates != true ||
            method == "bindings" && !PublishedBinding.Supported(query.PropertyName))
            return Failure("Unsupported", "Use sdkName and one supported property. Slider Value needs a compatible SDK.");
        if (method == "viewModel" && !PublishedModel.Filter(query.PropertyName))
            return Failure("InvalidPropertyName", "Use an exact CLR property identifier up to 512 characters.");
        if (sdkElement is not { } selected || selected.Id != elementId)
            return WinUiError("StaleElement");

        var result = await winSdk!.InspectData(method == "bindings" ? "binding" : method, selected.Generation,
            query.PropertyName, token, query.Cursor);
        if (result.Error == "StaleCursor")
            return Failure(result.Error, "The context changed. Request the first page.");
        if (result.Error == "StaleElement")
        {
            sdkElement = null;
            return WinUiError(result.Error);
        }
        if (result.Error == "Unsupported")
            return Failure(result.Error, "Select a TextBlock for Text, a Button for Command or CommandParameter, or a Slider for Value.");
        if (result.Error != null)
            return Failure(result.Error, "Select a simpler data context or request a single property.");
        if (result.Binding is { } b)
        {
            if (b.Update != null) bindingUpdate = (elementId, b.PropertyName, b.Update);
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "sdk", sourceEvaluated = false,
                b.PropertyName, b.Kind, b.Path, b.Mode, b.SourceKind, b.Item, b.HasConverter, b.ElementName,
                b.RelativeSource, coverage = "bindingExpression", transfer = "Unknown", toSourceId = b.Update?.ToSourceId
            });
        }
        var m = result.Model!;
        if (m.NextCursor != null) modelPage = (elementId, query.PropertyName, m.NextCursor);
        if (m.Offer != null) modelRead = (elementId, query.PropertyName!, m.Offer, m.Properties[0].PublicSetter);
        return Result(new
        {
            success = true, targetId, elementId, framework = "winui", source = "sdk", sourceEvaluated = false,
            m.Chain, m.Properties, m.PropertiesTruncated, m.NextCursor, readId = m.Offer?.ReadId,
            coverage = "visualContext", inheritance = "Unknown"
        });
    }
}
