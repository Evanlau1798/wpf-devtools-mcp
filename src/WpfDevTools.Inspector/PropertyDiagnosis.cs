using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record BindingScan(int Visited, int CheckedProperties, int SkippedBranches,
    int UnresolvedExpressions, IReadOnlyList<BoundProperty> Bindings, string Coverage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ValidationDetails? Validation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingDirections? Update = null);

internal sealed record BoundProperty(string Location, string Type, string? Name, string Owner,
    string PropertyName, string QualifiedProperty, IReadOnlyList<BindingPart> Parts);

// Preorder, with zero-based links within one DP. Keep the wire depth constant even
// for composite expressions. Only priority children have an active-child marker.
internal sealed record BindingPart(int? ParentIndex, string Kind, string Status, bool HasValidationError,
    bool? ActiveChild, string? Mode = null, string? UpdateSourceTrigger = null, bool? HasConverter = null,
    string? SourceKind = null, string? Path = null, string? PathState = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ResolutionState = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? UsingFallback = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PathSegment>? PathSegments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BindingPartId = null);

public sealed partial class WindowInspection
{
    internal PropertyResult Diagnose(string method, string? elementId, PropertyQuery query, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            token.ThrowIfCancellationRequested();
            if (method is "scope" or "xaml" or "styles" or "template" or "triggers" or "resources" or "layout" or "clipping" &&
                elementId != null && RequiresCustomChildren(elementId))
                return new(method switch
                {
                    "layout" or "clipping" => "LayoutUnavailable",
                    "scope" => "ScopeUnavailable", "xaml" => "XamlUnavailable", "resources" => "ResourcesUnavailable",
                    "styles" => "StyleUnavailable", "triggers" => "TriggersUnavailable", _ => "TemplateUnavailable"
                });
            var root = TreeRoot(elementId);
            if (root == null || ResolveVisual(root) is not { } node) return Stale();

            PropertyResult result;
            PropertyIndex? properties = null;
            if (method == "bindings")
            {
                ForgetBindingUpdate();
                ForgetBindingParts();
            }
            if (method == "source") ForgetLocalSelection();
            if (method is "layout" or "clipping")
                result = ReadLayout(node, method == "clipping", token);
            else if (method == "resources" && query.PropertyName == null)
                result = ReadResources(node, query.ResourceKey!, null, token);
            else if (method == "triggers")
                result = ReadTriggers(node, token);
            else if (method == "styles")
                result = ReadStyles(node, token);
            else if (method == "template")
                result = ReadTemplate(node, token);
            else if (method == "xaml")
                result = CaptureXaml(node, token);
            else if (method == "scope")
                result = ReadScope(node, query.PropertyName, token);
            else if (method == "viewModel")
            {
                var model = ReadViewModel(node, elementId, query, token, out var error);
                result = new(Error: error, ViewModel: model);
            }
            else
            {
                // Load WPF's validation DPs before capturing the registration snapshot.
                if (method == "validation") _ = Validation.ErrorsProperty;
                if (PropertyIndex.Open(query.PropertyName, token, out properties) is { } failure)
                    return new(failure);
                if (properties.Empty) return new("UnsupportedProperty");
                if (method is "bindings" or "validation")
                {
                    result = ScanBindings(node, root, properties, query.Recursive,
                        elementId != null && properties.Filtered && !query.Recursive,
                        method == "validation" ? new ValidationReader() : null, token, out var expression);
#if !NET8_0
                    // The isolated .NET 8 inspector offers read-only catalog scans only.
                    if (method == "bindings" && elementId != null && !query.Recursive &&
                        query.PropertyName is { } name && node is FrameworkElement field &&
                        result.Scan is { Bindings.Count: 1, UnresolvedExpressions: 0 } scan &&
                        properties.Resolve(field, out var resolved) == null && resolved != null)
                    {
                        if (OfferBindingUpdate(elementId, name, field, resolved.Id) is { } update)
                            result = result with { Scan = scan with { Update = update } };
                        else if (expression is MultiBindingExpression or PriorityBindingExpression)
                            result = result with { Scan = OfferBindingParts(elementId, name, resolved.Id, field, expression, scan) };
                    }
#endif
                }
                else
                {
                    if (properties.Resolve(node, out var property) is { } error) return new(error);
                    if (property == null) return new("UnsupportedProperty");
                    result = method == "resources" ? ReadResources(node, query.ResourceKey!, property.Id, token) :
                        method == "metadata" ? new(Metadata: property.Describe(node)) :
                        new(Source: ObserveLocal(elementId!, query.PropertyName!, node, property));
                }
            }

            token.ThrowIfCancellationRequested();
            if (result.Error == "StaleElement" || !ReferenceEquals(node, ResolveVisual(root)) ||
                elementId != null && (TreeRoot(elementId) is not { } current ||
                    !ReferenceEquals(node, ResolveVisual(current)))) return Stale();
            if (properties?.Verify(token) is { } changed) return new(changed);
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            return new("PropertyUnavailable");
        }

        PropertyResult Stale()
        {
            if (elementId == null) return new("StaleTarget");
            tree.Forget(elementId);
            selections.Remove(elementId);
            return new("StaleElement");
        }
    }

    private static PropertyResult ScanBindings(DependencyObject root, VisualAddress anchor, PropertyIndex properties,
        bool recursive, bool focused, ValidationReader? validation, CancellationToken token,
        out BindingExpressionBase? focusedExpression)
    {
        focusedExpression = null;
        var found = new List<BoundProperty>();
        var visited = new List<(VisualAddress Address, int Count)>();
        var expressions = new List<(DependencyObject Node, DependencyProperty Id, BindingExpressionBase Expression)>();
        int skipped = 0, checks = 0, unresolved = 0, remaining = MaxElements;
        string? failure = null;
        if (!Visit(root, anchor, "", 0))
            return new(failure ?? (validation == null ? "BindingLimit" : "ValidationLimit"));
        // WPF may publish errors on visuals with no applicable catalog properties.
        if (checks == 0 && validation == null) return new("UnsupportedProperty");

        foreach (var (address, count) in visited)
        {
            token.ThrowIfCancellationRequested();
            if (address.Current() is not { } item ||
                recursive && VisualTreeHelper.GetChildrenCount(item) != count ||
                validation?.Unchanged(item) == false) return new("StaleElement");
        }
        foreach (var (item, id, expression) in expressions)
        {
            token.ThrowIfCancellationRequested();
            if (!StoredBinding.TryRead(item, id, out var current, inspectTriggers: validation == null) ||
                !ReferenceEquals(expression, current))
                return new("StaleElement");
        }
        if (focused && expressions.Count == 1) focusedExpression = expressions[0].Expression;
        return new(Scan: new(visited.Count, checks, skipped, unresolved, found, properties.Coverage,
            validation?.Details));

        bool Probe(DependencyObject item, VisualAddress address, string location, DependencyProperty id,
            Type? owner, PropertyIndex.Group? group)
        {
            if (++checks > 1_048_576) return false;
            if (id.ReadOnly) return true;
            if ((checks & 255) == 0) token.ThrowIfCancellationRequested();
            if (!StoredBinding.TryRead(item, id, out var expression, inspectTriggers: validation == null)) unresolved++;
            if (expression == null) return true;

            owner ??= group!.DisplayOwner(item);
            var qualified = owner.FullName + "." + id.Name;
            if (address.Name?.Length > 128 || item.GetType().Name.Length > 128 ||
                owner.FullName == null || qualified.Length > 512) return false;
            expressions.Add((item, id, expression));
            if (validation != null) return validation.Probe(expression, qualified);

            var parts = new List<BindingPart>();
            if (!Append(expression, parts, null, null, focused, ref remaining)) return false;
            found.Add(new(location, item.GetType().Name, address.Name, owner.Name, id.Name, qualified, parts));
            return true;
        }

        bool Visit(DependencyObject item, VisualAddress address, string location, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (visited.Count + skipped >= MaxNodes || depth > MaxDepth) return false;
            if (item is PasswordBox)
            {
                skipped++;
                return true;
            }
            int count = recursive ? VisualTreeHelper.GetChildrenCount(item) : 0;
            visited.Add((address, count));
            if (validation?.Begin(item, address.Name, location) == false) return false;
            if (properties.Filtered)
            {
                failure = properties.Resolve(item, out var property);
                if (failure != null || property != null &&
                    !Probe(item, address, location, property.Id, property.Owner, null)) return false;
            }
            else
            {
                foreach (var group in properties.ForScan(item))
                    if (!Probe(item, address, location, group.Id, null, group)) return false;
            }
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(item, i);
                var next = location.Length == 0 ? $"{i}" : $"{location}.{i}";
                if (!Visit(child, new(child, address, i), next, depth + 1)) return false;
            }
            return true;
        }
    }

    private static string BindingSourceKind(Binding binding) =>
        binding.ElementName != null ? "ElementName" :
        binding.RelativeSource is { } relative ? "RelativeSource." + relative.Mode :
        binding.Source != null ? "Source" : "ImplicitOrUnknown";

    private static bool Append(BindingExpressionBase expression, List<BindingPart> parts,
        int? parent, bool? active, bool focused, ref int remaining)
    {
        if (remaining-- <= 0) return false;
        var index = parts.Count;
        var status = expression.Status.ToString();
        var invalid = expression.HasValidationError;
        switch (expression)
        {
            case BindingExpression single:
                var binding = single.ParentBinding;
                var path = binding.Path?.Path;
                bool simple = BindingSelection.SimplePath(path);
                var source = BindingSourceKind(binding);
                var resolution = simple && focused ? StoredPath.Read(single, path!, active) : null;
                parts.Add(new(parent, "Binding", status, invalid, active, binding.Mode.ToString(),
                    binding.UpdateSourceTrigger.ToString(), binding.Converter != null, source,
                    simple ? path : null, simple ? "MemberPath" : path == null ? "Unspecified" : "Withheld",
                    resolution?.State, resolution?.UsingFallback, resolution?.Segments));
                break;
            case MultiBindingExpression multi:
                var group = multi.ParentMultiBinding;
                parts.Add(new(parent, "MultiBinding", status, invalid, active, group.Mode.ToString(),
                    group.UpdateSourceTrigger.ToString(), group.Converter != null));
                foreach (var child in multi.BindingExpressions)
                    if (!Append(child, parts, index, null, focused, ref remaining)) return false;
                break;
            case PriorityBindingExpression priority:
                parts.Add(new(parent, "PriorityBinding", status, invalid, active));
                foreach (var child in priority.BindingExpressions)
                    if (!Append(child, parts, index, ReferenceEquals(child, priority.ActiveBindingExpression),
                        focused, ref remaining)) return false;
                break;
            default:
                return false;
        }
        return true;
    }
}
