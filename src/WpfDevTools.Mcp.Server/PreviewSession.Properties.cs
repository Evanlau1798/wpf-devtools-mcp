using System.IO;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> ResourceChain(string targetId, string elementId, string resourceKey,
        CancellationToken cancellationToken, string? propertyName = null) =>
        Property(targetId, "resources", elementId, new(propertyName, ResourceKey: resourceKey), cancellationToken);

    public Task<CallToolResult> Triggers(string targetId, string elementId, CancellationToken cancellationToken) =>
        Property(targetId, "triggers", elementId, new(null), cancellationToken);

    public Task<CallToolResult> AppliedStyles(string targetId, string elementId, CancellationToken cancellationToken) =>
        Property(targetId, "styles", elementId, new(null), cancellationToken);

    public Task<CallToolResult> TemplateTree(string targetId, string elementId, CancellationToken cancellationToken) =>
        Property(targetId, "template", elementId, new(null), cancellationToken);

    public Task<CallToolResult> Bindings(string targetId, CancellationToken cancellationToken,
        string? elementId = null, string? propertyName = null, bool recursive = false, bool declarationOnly = false) =>
        Property(targetId, declarationOnly ? "declaration" : "bindings", elementId, new(propertyName, recursive), cancellationToken);

    public Task<CallToolResult> ValidationErrors(string targetId, CancellationToken cancellationToken,
        string? elementId = null, bool observe = false) =>
        observe ? SampleValidation(targetId, elementId, cancellationToken)
            : Property(targetId, "validation", elementId, new(null, elementId == null), cancellationToken);

    public Task<CallToolResult> NameScope(string targetId, CancellationToken cancellationToken,
        string? elementId = null, string? name = null) =>
        Property(targetId, "scope", elementId, new(name), cancellationToken);

    private (string? Element, string? Filter, string Cursor)? modelPage;

    public Task<CallToolResult> ViewModel(string targetId, string elementId, CancellationToken cancellationToken,
        string? propertyName = null, string? cursor = null) =>
        Property(targetId, "viewModel", elementId, new(propertyName, Cursor: cursor), cancellationToken);

    public Task<CallToolResult> ValueSource(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken) =>
        Property(targetId, "source", elementId, new(propertyName), cancellationToken);

    public Task<CallToolResult> Metadata(string targetId, string elementId, string propertyName,
        CancellationToken cancellationToken) =>
        Property(targetId, "metadata", elementId, new(propertyName), cancellationToken);

    private Task<CallToolResult> Property(string targetId, string method, string? elementId, PropertyQuery query,
        CancellationToken cancellationToken) => ExecuteAsync(
            token => ReadProperty(targetId, method, elementId, query, token),
            TimeSpan.FromSeconds(winApp == null ? 8 : 20), cancellationToken);

    private async Task<CallToolResult> ReadProperty(string targetId, string method, string? elementId,
        PropertyQuery query, CancellationToken token)
    {
        if (targetId != address) return Stale();
        if (winApp?.ExternalMutation != null && method != "layout") return WinUiError("ExistingWindowOnly");
        if (method is "bindings" or "declaration") bindingUpdate = null;
        if (method == "declaration") return await WinAppDeclaredBinding(targetId, elementId, query, token);
        if (method == "source") localSelection = null;
        if (method == "viewModel")
        {
            if (query.Cursor != null && modelPage != (elementId, query.PropertyName, query.Cursor))
                return Failure("StaleCursor", "Use the latest cursor on the same selection and filter.");
            modelPage = null;
            modelRead = null;
            modelEdit = null;
        }
        if (method == "bindings" && winApp != null && elementId != null && fieldId == elementId && fieldPath != null)
            return await WithWinUiErrors(limit => WinAppBinding(targetId, elementId, query, limit), token);
        if (method is "bindings" or "viewModel" && winSdk?.DataInspection == true)
            return await WithWinUiErrors(limit => SdkData(targetId, elementId, method, query, limit), token, fromSdk: true);
        if (method is "layout" or "clipping" && winSdk != null &&
            (winApp == null || sdkElement is { } active && active.Id == elementId))
            return await WithWinUiErrors(limit => SdkGeometry(targetId, elementId, method, limit), token, fromSdk: true);
        if (method == "clipping" && HasWinUi)
            return Failure("Unsupported", "WinApp layout metrics do not identify clip geometry or occlusion.");
        if (method == "resources" && HasWinUi)
            return await WinAppResource(targetId, elementId, query, token);
        if (method == "triggers" && HasWinUi)
            return winSdk?.VisualStates == true
                ? await WithWinUiErrors(limit => ReadStateGroups(targetId, elementId, limit), token, fromSdk: true)
                : RequiresStates();
        if (method == "template" && HasWinUi)
        {
            if (winSdk?.TemplateBindings != true)
                return Failure("Unsupported", "Use a WinUI 3 SDK with templateBindings and select by sdkName.");
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.Template(item.Generation, limit);
                if (result.Error != null) return WinUiError(result.Error);
                var report = result.TemplateParts!;
                return Result(new
                {
                    success = true, targetId, elementId, source = "sdk", snapshotId = Guid.NewGuid().ToString("N"),
                    state = "Realized", report.OwnerType, complete = false, namesVerified = false,
                    evidence = report.HasFrameworkRoot ? "FrameworkTemplatePart" : "TemplatedParentBinding",
                    report.SkippedBranches, report.Nodes
                });
            }, token, fromSdk: true);
        }
        if (method == "styles" && HasWinUi)
        {
            if (winSdk?.ExplicitStyles != true)
                return Failure("Unsupported", "Use a WinUI 3 SDK with explicitStyles and select by sdkName.");
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.Styles(item.Generation, limit);
                if (result.Error != null) return WinUiError(result.Error);
                var report = result.StyleChain!;
                return Result(new
                {
                    success = true, targetId, elementId, source = "sdk", report.LocalState,
                    complete = false, implicitStyle = "unknown", themeStyle = "unknown",
                    styles = report.Chain.Select((row, depth) => new
                    {
                        layer = "Style", depth, row.Instance, row.TargetType, row.IsSealed, row.SetterCount
                    }).ToArray()
                });
            }, token, fromSdk: true);
        }
        if (method == "xaml" && HasWinUi)
        {
            if (winSdk?.XamlSnippets != true)
                return Failure("Unsupported", "Use a WinUI 3 SDK that advertises serializeToXaml and select by sdkName.");
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.Xaml(item.Generation, limit);
                return result.Error != null ? WinUiError(result.Error) :
                    PresentXaml(targetId, elementId, result.Snippet!, winUi: true);
            }, token, fromSdk: true);
        }
        if (method == "source" && winSdk?.LayoutValues == true &&
            (winApp == null || sdkElement is { } selectedSdk && selectedSdk.Id == elementId))
        {
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            if (WinUiDefinition.Thickness(query.PropertyName) && !winSdk.ThicknessProperties)
                return Failure("Unsupported", "Use a WinUI SDK with thicknessProperties.");
            if (WinUiDefinition.Boolean(query.PropertyName) && !winSdk.BooleanProperties)
                return Failure("Unsupported", "Use a WinUI SDK with booleanProperties.");
            if (!WinUiDefinition.Writable(query.PropertyName, winSdk.BooleanProperties, winSdk.ThicknessProperties))
                return Failure("UnsupportedProperty", "Select a writable WinUI layout property such as Width or Grid.Row.");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.LayoutValue(item.Generation, query.PropertyName!, limit);
                if (result.Error == "UnsupportedProperty")
                    return Failure(result.Error, "Select a built-in WinUI element to which this property applies.");
                if (result.Error != null) return WinUiError(result.Error);
                var row = result.LayoutValue!;
                var dp = new WinUiDefinition(row.TargetType, row.QualifiedName, row.Value);
                bool nonFinite = dp.PropertyType == "Double" && row.Value.ValueKind == JsonValueKind.String;
                return Result(new
                {
                    success = true, targetId, elementId, framework = "winui", source = "sdk", coverage = "layoutValues",
                    dp.Owner, propertyName = dp.Name, dp.PropertyType, dp.TargetType, baseSource = "Unknown",
                    valueState = nonFinite ? "NonFinite" : "Value", row.Value, row.AnimationBase,
                    row.LocalState, row.BindingExpression, sourceEvaluated = false
                });
            }, token, fromSdk: true);
        }
        if (method == "metadata" && HasWinUi)
        {
            if (winSdk?.PropertyMetadata != true)
                return Failure("Unsupported", "Use a WinUI 3 SDK with propertyMetadata and select by sdkName.");
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            if (WinUiDefinition.Thickness(query.PropertyName) && !winSdk.ThicknessProperties)
                return Failure("Unsupported", "Use a WinUI SDK with thicknessProperties.");
            if (WinUiDefinition.Boolean(query.PropertyName) && !winSdk.BooleanProperties)
                return Failure("Unsupported", "Use a WinUI SDK with booleanProperties.");
            if (WinUiDefinition.Canonical(query.PropertyName) == null)
                return Failure("UnsupportedProperty", "Use a supported WinUI layout property such as Width or Grid.Row.");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.Metadata(item.Generation, query.PropertyName!, limit);
                if (result.Error == "UnsupportedProperty")
                    return Failure(result.Error, "Select a built-in WinUI element to which this property applies.");
                if (result.Error != null) return WinUiError(result.Error);
                var dp = result.Definition!;
                var nonFinite = dp.PropertyType == "Double" && dp.DefaultValue.ValueKind == JsonValueKind.String;
                return Result(new
                {
                    success = true, targetId, elementId, source = "sdk",
                    metadata = new
                    {
                        dp.Owner, registeredOwner = (string?)null, propertyName = dp.Name, dp.TargetType, dp.PropertyType,
                        dp.Attached, dp.ReadOnly, defaultState = nonFinite ? "NonFinite" : "Value", dp.DefaultValue,
                        inherits = (bool?)null, affectsMeasure = (bool?)null, affectsArrange = (bool?)null,
                        affectsRender = (bool?)null, bindsTwoWayByDefault = (bool?)null,
                        defaultUpdateSourceTrigger = (string?)null, isNotDataBindable = (bool?)null
                    }
                });
            }, token, fromSdk: true);
        }
        if (method == "scope" && HasWinUi)
        {
            if (winSdk?.DeclaredNames != true)
                return Failure("Unsupported", "The visual tree cannot prove name registration. Use an SDK with declaredNames.");
            if (sdkElement is not { } item || item.Id != elementId) return WinUiError("StaleElement");
            if (query.PropertyName != null && !WinUiMessage.ValidName(query.PropertyName))
                return Failure("InvalidName", "Supply one valid, case-sensitive WinUI name.");
            return await WithWinUiErrors(async limit =>
            {
                var result = await winSdk.Names(item.Generation, query.PropertyName, limit);
                if (result.Error != null) return WinUiError(result.Error);
                return Result(new
                {
                    success = true, targetId, elementId, ownerElementId = elementId, source = "sdk",
                    snapshotId = Guid.NewGuid().ToString("N"), kind = "ApplicationDeclared",
                    complete = false, registration = "unverified",
                    entries = result.DeclaredEntries!.ToDictionary(row => row.Name,
                        row => new { row.Instance, row.Type, elementId = (string?)null }, StringComparer.Ordinal)
                });
            }, token, fromSdk: true);
        }
        if (method == "validation" && HasWinUi)
            return await WithWinUiErrors(limit => WinUiValidationErrors(targetId, elementId, limit), token, fromSdk: true);
        if (winSdk != null && winApp == null) return RequiresOfficial();
        if (winApp != null)
            return await WinUiProperty(targetId, method, elementId, query, token);
        if (pipe == null || selected?.IsCurrent() != true)
        {
            Reset();
            return Stale();
        }
        if (!query.Valid(method, elementId))
        {
            if (elementId != null && (elementId.Length != 32 || !Guid.TryParseExact(elementId, "N", out _)))
                return Failure("InvalidElement", "Select a current WPF tree element.");
            if (method == "resources" && !query.ValidResourceKey)
                return Failure("InvalidResourceKey", "Use an exact string key up to 256 UTF-16 code units.");
            if (method == "scope") return Failure("InvalidName", "Use an exact, nonblank name up to 128 characters.");
            return method == "viewModel"
                ? Failure("InvalidPropertyName", "Use a nonblank CLR property name of up to 512 characters.")
                : UnsupportedProperty();
        }

        var reply = await Exchange(method, elementId, token, property: query);
        if (reply is not { Property: { } result, Observation: null, Summary: null, Binding: null,
            Number: null, Runtime: null }) throw new InvalidDataException();

        if (result.Layout != null || result.Clipping != null)
            return LayoutReport(targetId, elementId, method, result);
        if (result.Resources is { } resources)
            return ResourceResult(targetId, elementId, method, query, result, resources);
        if (result.Triggers is { } triggers)
        {
            if (method != "triggers" || result is not { Error: null, Styles: null, Template: null, Scope: null,
                    Xaml: null, ViewModel: null, Scan: null, Source: null, Metadata: null } ||
                triggers.Length > 128 || triggers.Any(t => t == null || t.Setters.Any(w => w == null ||
                    w.WinnerIndex is int winner && (winner < 0 || winner >= triggers.Length)) ||
                    t.Conditions.Any(c => c == null)) ||
                triggers.Sum(t => t.Setters.Count + t.Conditions.Count) > 512) throw new InvalidDataException();
            return Result(new { success = true, targetId, elementId, triggers, sourceEvaluated = false });
        }
        if (result.Styles != null || result.Template != null)
        {
            if (result is not { Error: null, Scope: null, Xaml: null, ViewModel: null, Scan: null,
                Source: null, Metadata: null }) throw new InvalidDataException();
            if (method == "styles" && result.Styles is { } applied && result.Template == null)
            {
                if (applied.Styles.Count > 64 || applied.Styles.Any(row =>
                        row is not { Layer: "Style" or "Theme", Depth: >= 0 and < 64,
                            TargetType.Length: > 0 and <= 128, SetterCount: >= 0 and <= 512 } ||
                        row.SetterProperties.Count > row.SetterCount ||
                        row.SetterProperties.Any(n => n is not { Length: > 0 and <= 128 })))
                    throw new InvalidDataException();
                return Result(new
                {
                    success = true, targetId, elementId, applied.BaseSource, applied.IsExpression, applied.Styles
                });
            }
            if (method != "template" || result.Template is not { } template || result.Styles != null ||
                template.State is not ("NoTemplate" or "NotRealized" or "Realized") ||
                template.Nodes.Count > 256 || template.SkippedBranches < 0) throw new InvalidDataException();
            for (int i = 0; i < template.Nodes.Count; i++)
            {
                var row = template.Nodes[i];
                if (row is not { Type.Length: > 0 and <= 128 } || row.Name?.Length > 128 ||
                    (i == 0 ? row.ParentIndex != null : row.ParentIndex is not int parent || parent < 0 || parent >= i) ||
                    row.ElementId != null && !Guid.TryParseExact(row.ElementId, "N", out _))
                    throw new InvalidDataException();
            }
            return Result(new
            {
                success = true, targetId, elementId, snapshotId = Guid.NewGuid().ToString("N"),
                template.State, template.OwnerType, template.TemplateType, template.BaseSource,
                template.NamesVerified, template.SkippedBranches, template.Nodes
            });
        }
        if (result.Xaml is { } nodes)
        {
            if (method != "xaml" || result is not { Error: null, ViewModel: null, Scope: null, Scan: null,
                Source: null, Metadata: null }) throw new InvalidDataException();
            return PresentXaml(targetId, elementId, nodes);
        }
        if (result.Scope is { } scope)
        {
            if (method != "scope" || result is not { Error: null, ViewModel: null, Scan: null, Source: null, Metadata: null } ||
                scope.Kind is not ("Template" or "Registered") || scope.Entries.Count > 64 ||
                scope.OwnerElementId != null && !Guid.TryParseExact(scope.OwnerElementId, "N", out _) ||
                scope.Entries.Any(p => p.Key.Length is 0 or > 128 ||
                    query.PropertyName != null && p.Key != query.PropertyName ||
                    p.Value is not { Type.Length: > 0 and <= 128, Instance: >= 0 and < 64 } ||
                    p.Value.ElementId != null && !Guid.TryParseExact(p.Value.ElementId, "N", out _)))
                throw new InvalidDataException();
            return Result(new
            {
                success = true, targetId, elementId, snapshotId = Guid.NewGuid().ToString("N"),
                scope.Kind, scope.OwnerElementId, scope.Complete, scope.Entries
            });
        }
        if (result.ViewModel is { } model)
        {
            if (method != "viewModel" || result is not { Error: null, Scan: null, Source: null, Metadata: null } ||
                model.Chain.Count is < 1 or > 64 || model.Chain.Any(step => step == null) ||
                model.Chain[^1].ParentKind != "Window" ||
                !ModelPages.Valid(query.Cursor, model.Properties.Count, model.PropertiesTruncated, model.NextCursor) ||
                model.Properties.Any(p => p == null || query.PropertyName != null && p.Name != query.PropertyName))
                throw new InvalidDataException();
            if (model.NextCursor != null) modelPage = (elementId, query.PropertyName, model.NextCursor);
            if (model.Offer is { } offer)
            {
                if (query.Cursor != null || !offer.Matches(query.PropertyName, model.Properties, model.PropertiesTruncated))
                    throw new InvalidDataException();
                modelRead = (elementId!, query.PropertyName!, offer, model.Properties[0].PublicSetter);
            }
            return Result(new
            {
                success = true, targetId, elementId, model.Chain, model.Properties, model.PropertiesTruncated,
                model.NextCursor, readId = model.Offer?.ReadId,
                sourceEvaluated = false
            });
        }
        if (result is { Error: { } error, Scan: null, Source: null, Metadata: null })
        {
            if (error == "StaleTarget")
            {
                Reset();
                return Stale();
            }
            return error switch
            {
                "StaleElement" => Failure(error, "Select a fresh tree node after a layout or data change."),
                "UnsupportedProperty" => UnsupportedProperty(),
                "AmbiguousProperty" => Failure(error, "Use an exact full owner and property name from qualifiedProperty."),
                "PropertyRegistryBusy" or "PropertyRegistryChanged" =>
                    Failure(error, "Property registration is in progress. Retry the same query."),
                "PropertyRegistryLimit" => Failure(error, "The WPF registration table exceeds the inspection limit."),
                "PropertyRegistryUnavailable" => Failure(error, "The WPF registration table could not be verified."),
                "BindingLimit" => Failure(error, "Narrow the subtree or specify one property. No partial data was returned."),
                "ValidationLimit" => Failure(error, "Inspect one element or reduce the error set. No partial data was returned."),
                "LayoutPending" => Failure(error, "Wait for the app to finish layout, then read again."),
                "LayoutCollapsed" => Failure(error, "Check collapsedDistance in get_layout_info for the collapsed visual."),
                "LayoutUnavailable" => Failure(error, "Select a realized 2D WPF element with a supported visual path."),
                "LayoutLimit" => Failure(error, "The selected visual path or clip geometry exceeds the inspection limit."),
                "StyleUnavailable" => Failure(error, "Select a WPF FrameworkElement with verified style storage."),
                "ResourceLimit" => Failure(error, "The resource chain exceeds the inspection limit."),
                "ResourcesUnavailable" => Failure(error, "Select a WPF element with a verifiable resource path."),
                "TriggerLimit" => Failure(error, "The trigger declarations exceed the inspection limit."),
                "TriggersUnavailable" => Failure(error, "Select a WPF element with supported trigger storage."),
                "StyleLimit" => Failure(error, "The applied style chains exceed the inspection limit."),
                "TemplateUnavailable" => Failure(error, "Select a WPF Control with a verifiable template root."),
                "TemplateLimit" => Failure(error, "The template exceeds the inspection limit."),
                "ScopeUnavailable" => Failure(error, "Select an element inside a realized built-in WPF name scope."),
                "ScopeLimit" => Failure(error, "Narrow the result to one registered name. No partial list was returned."),
                "XamlUnavailable" => Failure(error, "Select a supported WPF content root with a verifiable visual path."),
                "XamlLimit" => Failure(error, "Choose a smaller element. No partial XAML was returned."),
                "ContextUnavailable" => Failure(error, "Choose a WPF framework element with a parent path to this window."),
                "StaleCursor" when query.Cursor != null => Failure(error, "The context changed. Request the first page."),
                "ViewModelLimit" => Failure(error, "Filter the declaration by name or select a shallower element."),
                "PropertyUnavailable" => Failure(error, "The property could not be inspected in this state."),
                _ => throw new InvalidDataException()
            };
        }
        if (result.Error != null) throw new InvalidDataException();
        if (method is "bindings" or "validation" && result is { Scan: { } scan, Source: null, Metadata: null })
        {
            if ((wpf48 ? scan.Coverage != "wpf-button-local" : scan.Coverage is not ("wpf-registered" or "wpf-catalog")) ||
                scan.Visited is < 1 or > 2048 || scan.CheckedProperties is < 0 or > 1_048_576 || scan.SkippedBranches < 0 ||
                scan.CheckedProperties == 0 && (scan.Coverage != "wpf-catalog" ||
                    scan.Validation is not { BindingIssues.Count: 0 } || scan.Validation.Errors.Any(e =>
                        e is not { QualifiedProperty: null, PartIndex: null, BindingStatus: null, Origin: "Unknown" or "BindingGroup" })) ||
                scan.UnresolvedExpressions < 0 || scan.UnresolvedExpressions > scan.CheckedProperties ||
                (method == "validation") != (scan.Validation != null) ||
                scan.Bindings.Count > 64 || scan.Bindings.Any(b => b is not { Parts.Count: > 0 } ||
                    b.Parts.Any(p => p == null)) || scan.Bindings.Sum(b => b.Parts.Count) > 64)
                throw new InvalidDataException();
            ValidatePartOffers(elementId, query, scan);
            RememberDirections(elementId, query, scan);
            if (scan.Validation is { } validation)
            {
                if (scan.Bindings.Count != 0 || validation.Errors.Count > 64 || validation.BindingIssues.Count > 64 ||
                    validation.Errors.Any(e => e == null) || validation.BindingIssues.Any(e => e == null) ||
                    elementId != null && (scan.Visited != 1 || scan.SkippedBranches != 0))
                    throw new InvalidDataException();
                return Result(new
                {
                    success = true, targetId, elementId, scope = query.Recursive ? "window" : "element",
                    scan.Coverage, coverageReason = scan.Coverage == "wpf-catalog" ? "PropertyRegistryUnavailable" : null,
                    scan.Visited, scan.CheckedProperties, scan.SkippedBranches, scan.UnresolvedExpressions,
                    validation.Errors, validation.BindingIssues, pendingValidation = "Unobserved", sourceEvaluated = false
                });
            }
            return Result(new
            {
                success = true, targetId, elementId, query.Recursive, query.PropertyName,
                scan.Coverage, coverageReason = scan.Coverage == "wpf-catalog" ? "PropertyRegistryUnavailable" : null,
                scan.Visited, scan.CheckedProperties, scan.SkippedBranches,
                scan.UnresolvedExpressions, scan.Bindings, sourceEvaluated = false,
                toSourceId = scan.Update?.ToSourceId, toTargetId = scan.Update?.ToTargetId
            });
        }
        if (method == "source" && result is { Source: { } source, Scan: null, Metadata: null })
        {
            if (source.ChangeId != null)
            {
                if (!ModelPages.Key(source.ChangeId) || source.StyleAction is not (null or "apply" or "restore") ||
                    !LocalValues.Allows(source, source.StyleAction) || source.PropertyType is not { } type ||
                    !LocalValues.ValidReadback(source, type)) throw new InvalidDataException();
                localSelection = (elementId!, query.PropertyName!, source);
            }
            return Result(new
            {
                success = true, targetId, elementId, source.Owner, source.PropertyName, source.BaseSource,
                source.IsExpression, source.IsAnimated, source.IsCoerced, source.IsCurrent, source.ValueState,
                source.Value, source.PropertyType, source.ChangeId, source.StyleAction, sourceEvaluated = false
            });
        }
        if (method == "metadata" && result is { Metadata: { } metadata, Scan: null, Source: null })
            return Result(new { success = true, targetId, elementId, metadata });
        throw new InvalidDataException();
    }

    private Task<CallToolResult> WinUiProperty(string targetId, string method, string? elementId,
        PropertyQuery query, CancellationToken token)
    {
        if (method is not ("source" or "layout"))
            return Task.FromResult(Failure("Unsupported", "Use get_dp_value_source for supported WinUI fields."));
        if (elementId == null || elementId.Length != 32 || !Guid.TryParseExact(elementId, "N", out _))
            return Task.FromResult(Failure("InvalidElement", "Select a current WinUI tree element or named field."));
        if (method == "layout")
            return WithWinUiErrors(async limit =>
            {
                var facts = await winApp!.Layout(elementId, elementId == fieldId ? fieldPath : null, limit);
                if (facts == null) return WinUiError("StaleElement");
                return Result(new
                {
                    success = true, targetId, elementId, framework = "winui", source = "winapp", unit = "dip",
                    facts.Actual, facts.Desired, facts.Render, facts.RootOrigin, facts.ParentOrigin,
                    layoutValidity = "Unknown"
                });
            }, token);
        var property = query.PropertyName switch
        {
            "Width" or "FrameworkElement.Width" => "Width",
            "Height" or "FrameworkElement.Height" => "Height",
            "Visibility" or "UIElement.Visibility" => "Visibility",
            "Style" or "FrameworkElement.Style" => "Style",
            "Template" or "Control.Template" => "Template",
            _ => null
        };
        if (property == null)
            return Task.FromResult(WinUiError("UnsupportedProperty"));
        return WithWinUiErrors(async limit =>
        {
            var reading = await winApp!.ValueSource(elementId, elementId == fieldId ? fieldPath : null, property, limit);
            if (reading == null) return WinUiError("StaleElement");
            return Result(new
            {
                success = true, targetId, elementId, framework = "winui", reading.Owner, reading.PropertyName,
                reading.BaseSource, reading.ValueState, reading.Value
            });
        }, token);
    }

    private static CallToolResult UnsupportedProperty() => Failure("UnsupportedProperty",
        "Use an applicable registered WPF property with exact casing, such as TextBox.Text or Grid.Row.");
}
