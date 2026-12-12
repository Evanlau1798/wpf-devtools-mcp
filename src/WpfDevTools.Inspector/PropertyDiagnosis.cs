using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record BindingScan(int Visited, int CheckedProperties, int SkippedBranches,
    IReadOnlyList<BoundProperty> Bindings);

internal sealed record BoundProperty(string Location, string Type, string? Name, string Owner,
    string PropertyName, IReadOnlyList<BindingPart> Parts);

// Preorder, with zero-based links within one DP. Keep the wire depth constant even
// for composite expressions. Only priority children have an active-child marker.
internal sealed record BindingPart(int? ParentIndex, string Kind, string Status, bool HasValidationError,
    bool? ActiveChild, string? Mode = null, string? UpdateSourceTrigger = null, bool? HasConverter = null,
    string? SourceKind = null, string? Path = null, string? PathState = null);

public sealed partial class WindowInspection
{
    internal PropertyResult Diagnose(string method, string? elementId, PropertyQuery query, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            token.ThrowIfCancellationRequested();
            var root = TreeRoot(elementId);
            if (root == null || ResolveVisual(root) is not { } node) return Stale();

            var properties = WpfProperty.Select(query.PropertyName);
            if (properties.Length == 0) return new("UnsupportedProperty");
            PropertyResult result;
            if (method == "bindings")
            {
                result = ScanBindings(node, root, properties, query.Recursive, token);
            }
            else
            {
                var property = properties.SingleOrDefault(p => p.Applies(node));
                if (property == null) return new("UnsupportedProperty");
                result = method == "metadata" ? new(Metadata: property.Describe(node)) :
                    new(Source: property.Observe(node));
            }

            token.ThrowIfCancellationRequested();
            if (result.Error == "StaleElement" || !ReferenceEquals(node, ResolveVisual(root)) ||
                elementId != null && (TreeRoot(elementId) is not { } current ||
                    !ReferenceEquals(node, ResolveVisual(current)))) return Stale();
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

    private static PropertyResult ScanBindings(DependencyObject root, VisualAddress anchor, WpfProperty[] properties,
        bool recursive, CancellationToken token)
    {
        var found = new List<BoundProperty>();
        var visited = new List<(VisualAddress Address, int Count)>();
        var expressions = new List<(DependencyObject Node, DependencyProperty Id, BindingExpressionBase Expression)>();
        int skipped = 0, checks = 0, remaining = MaxElements;
        if (!Visit(root, anchor, "", 0)) return new("BindingLimit");
        if (checks == 0 && !recursive) return new("UnsupportedProperty");

        foreach (var (address, count) in visited)
        {
            token.ThrowIfCancellationRequested();
            if (address.Current() is not { } item ||
                recursive && VisualTreeHelper.GetChildrenCount(item) != count) return new("StaleElement");
        }
        foreach (var (item, id, expression) in expressions)
            if (!ReferenceEquals(expression, BindingOperations.GetBindingExpressionBase(item, id)))
                return new("StaleElement");
        return new(Scan: new(visited.Count, checks, skipped, found));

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
            foreach (var property in properties)
            {
                if (!property.Applies(item)) continue;
                checks++;
                if (!DependencyPropertyHelper.GetValueSource(item, property.Id).IsExpression ||
                    BindingOperations.GetBindingExpressionBase(item, property.Id) is not { } expression) continue;

                var parts = new List<BindingPart>();
                if (!Append(expression, parts, null, null, ref remaining)) return false;
                if (address.Name?.Length > 128 || item.GetType().Name.Length > 128) return false;
                found.Add(new(location, item.GetType().Name, address.Name, property.Owner.Name, property.Id.Name, parts));
                expressions.Add((item, property.Id, expression));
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

    private static bool Append(BindingExpressionBase expression, List<BindingPart> parts,
        int? parent, bool? active, ref int remaining)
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
                var source = binding.ElementName != null ? "ElementName" :
                    binding.RelativeSource is { } relative ? "RelativeSource." + relative.Mode :
                    binding.Source != null ? "Source" : "ImplicitOrUnknown";
                parts.Add(new(parent, "Binding", status, invalid, active, binding.Mode.ToString(),
                    binding.UpdateSourceTrigger.ToString(), binding.Converter != null, source,
                    simple ? path : null, simple ? "MemberPath" : path == null ? "Unspecified" : "Withheld"));
                break;
            case MultiBindingExpression multi:
                var group = multi.ParentMultiBinding;
                parts.Add(new(parent, "MultiBinding", status, invalid, active, group.Mode.ToString(),
                    group.UpdateSourceTrigger.ToString(), group.Converter != null));
                foreach (var child in multi.BindingExpressions)
                    if (!Append(child, parts, index, null, ref remaining)) return false;
                break;
            case PriorityBindingExpression priority:
                parts.Add(new(parent, "PriorityBinding", status, invalid, active));
                foreach (var child in priority.BindingExpressions)
                    if (!Append(child, parts, index, ReferenceEquals(child, priority.ActiveBindingExpression),
                        ref remaining)) return false;
                break;
            default:
                return false;
        }
        return true;
    }
}
