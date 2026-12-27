using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;
using WpfDevTools.Mcp.Server.WinUI;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private Task<CallToolResult> WinUiButton(string targetId, string elementId, CancellationToken token)
    {
        if (winSdk?.ButtonState != true)
            return Task.FromResult(Failure("Unsupported", "Use a WinUI SDK with buttonState and select a Button by sdkName."));
        return WithWinUiErrors(async limit =>
        {
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            var report = await winSdk.ObserveButton(item.Generation, limit);
            if (report.Error == "Unsupported") return Failure("Unsupported", "Select a built-in Button by sdkName.");
            if (report.Error != null)
            {
                sdkElement = null;
                return WinUiError(report.Error);
            }
            var state = report.Button!;
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "sdk", coverage = "buttonState",
                state.IsEnabled, state.IsHitTestVisible, state.HitTestBlockedDepth, state.FocusState, state.IsTabStop,
                state.AllowFocusOnInteraction, state.IsPressed, pointerHit = "Unknown", commandEvaluated = false
            });
        }, token, fromSdk: true);
    }

    private Task<CallToolResult> WinAppResource(string targetId, string? elementId, PropertyQuery query, CancellationToken token)
    {
        if (winApp == null || query.PropertyName is not ("Width" or "FrameworkElement.Width"))
            return Task.FromResult(Failure("Unsupported", "Select a WinApp TextBlock and provide Width for declaration evidence."));
        if (elementId == null || elementId != fieldId || fieldPath is not { } selected)
            return Task.FromResult(WinUiError("StaleElement"));
        if (!query.ValidResourceKey || !WinUiDeclaration.SimpleKey(query.ResourceKey))
            return Task.FromResult(Failure("InvalidResourceKey", "Use a simple, case-sensitive ASCII identifier up to 256 characters."));
        return WithWinUiErrors(async limit =>
        {
            var declaration = await winApp.Declaration(elementId, selected,
                json => WinUiDeclaration.Width(json, selected, query.ResourceKey!), limit);
            if (declaration == null) return WinUiError("StaleElement");
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "winapp", propertyName = "Width",
                coverage = "widthDeclaration", declaration, currentSource = "Unknown", complete = false
            });
        }, token);
    }

    private Task<CallToolResult> WinAppDeclaredBinding(string targetId, string? elementId, PropertyQuery query,
        CancellationToken token)
    {
        if (winApp == null || query.Recursive || query.PropertyName is not ("Width" or "Text"))
            return Task.FromResult(Failure("Unsupported", "Use declarationOnly for one WinApp TextBlock, Width or Text."));
        if (elementId == null || elementId != fieldId || fieldPath is not { } selected)
            return Task.FromResult(WinUiError("StaleElement"));
        return WithWinUiErrors(async limit =>
        {
            var binding = await winApp.Declaration(elementId, selected,
                json => WinUiDeclaration.Binding(json, selected, query.PropertyName), limit);
            if (binding == null) return WinUiError("StaleElement");
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "winapp", query.PropertyName,
                coverage = "bindingDeclaration", binding.Declaration, binding.ExplicitMode,
                currentBinding = "Unknown", transfer = "Unknown", complete = false
            });
        }, token);
    }

    private async Task<CallToolResult> WinAppBinding(string targetId, string elementId, PropertyQuery query,
        CancellationToken token)
    {
        if (query.Recursive || query.PropertyName is not ("Width" or "FrameworkElement.Width"))
            return Failure("Unsupported", "For a WinApp field use Width without recursion. For visible Text, use read_winui_field with textBinding.");
        var width = await winApp!.ValueSource(elementId, fieldPath, "Width", token);
        return WidthBinding(targetId, elementId, width);
    }

    internal static CallToolResult WidthBinding(string targetId, string elementId, WinUiValue? width)
    {
        if (width == null) return WinUiError("StaleElement");
        if (width is not { PropertyName: "Width", Owner: "FrameworkElement" }) return WinUiError("SourceUnavailable");
        return Result(new
        {
            success = true, targetId, elementId, framework = "winui", source = "winapp", sourceEvaluated = false,
            propertyName = "Width", kind = width.BaseSource == "Binding" ? "Binding" : "Unknown",
            coverage = "widthSource", transfer = "Unknown"
        });
    }

    private async Task<CallToolResult> SdkData(string targetId, string? elementId, string method, PropertyQuery query,
        CancellationToken token)
    {
        if (query.Recursive && (method != "bindings" || winSdk?.BindingSubtrees != true ||
            elementId == null || !PublishedBinding.Supported(query.PropertyName)))
            return Failure("Unsupported", "Recursive WinUI bindings require bindingSubtree, sdkName and one non-list property.");
        if (elementId == null ||
            method == "bindings" && query.PropertyName == "Value" && winSdk?.BindingUpdates != true ||
            method == "bindings" && !PublishedBinding.Supported(query.PropertyName,
                winSdk?.LayoutBindings == true, winSdk?.ListBindings == true, winSdk?.BooleanProperties == true,
                winSdk?.ThicknessProperties == true))
            return Failure("Unsupported", "Use one supported property. Layout queries need layoutBindings; listName requires listBindings.");
        if (method == "viewModel" && !PublishedModel.Filter(query.PropertyName))
            return Failure("InvalidPropertyName", "Use an exact CLR property identifier up to 512 characters.");
        if (sdkElement is not { } selected || selected.Id != elementId)
            return WinUiError("StaleElement");

        var operation = query.Recursive ? "bindingTree" : method == "bindings" ? "binding" : method;
        var result = await winSdk!.InspectData(operation, selected.Generation,
            query.PropertyName, token, query.Cursor);
        if (result.Error == "StaleCursor")
            return Failure(result.Error, "The context changed. Request the first page.");
        if (result.Error == "StaleElement")
        {
            sdkElement = null;
            return WinUiError(result.Error);
        }
        if (result.Error == "BindingLimit")
            return Failure(result.Error, "Select a smaller subtree. Limits are 12000 nodes, 64 bindings and a 128 KiB SDK reply.");
        if (result.Error == "Unsupported")
            return Failure(result.Error, "Check the selected control. listName allows only get_bindings for ItemsSource, SelectedItem or SelectedIndex.");
        if (result.Error != null)
            return Failure(result.Error, "Select a simpler data context or request a single property.");
        if (result.BindingTree is { } tree)
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "sdk", sourceEvaluated = false,
                query.PropertyName, coverage = "visualBindingExpressions", transfer = "Unknown",
                tree.Visited, tree.SkippedBranches, tree.Unknown,
                bindings = tree.Bindings.Select(row => new
                {
                    row.Index, row.Depth, row.Type, row.Name, row.Fact.Path, row.Fact.Mode, row.Fact.SourceKind,
                    row.Fact.Item, row.Fact.HasConverter, row.Fact.ElementName, row.Fact.RelativeSource, row.Fact.ClrPath
                }).ToArray()
            });
        if (result.Binding is { } b)
        {
            if (b.Update != null) bindingUpdate = (elementId, b.PropertyName, b.Update);
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", source = "sdk", sourceEvaluated = false,
                b.PropertyName, b.Kind, b.Path, b.Mode, b.SourceKind, b.Item, b.HasConverter, b.ElementName,
                b.RelativeSource, b.ClrPath, coverage = "bindingExpression", transfer = "Unknown",
                toSourceId = b.Update?.ToSourceId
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
