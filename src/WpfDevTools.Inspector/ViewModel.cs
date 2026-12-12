using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record ViewModelInfo(IReadOnlyList<ContextEntry> Chain,
    IReadOnlyList<ModelProperty> Properties, bool PropertiesTruncated);

internal sealed record ContextEntry(string Type, string Name, string ParentKind, string BaseSource,
    bool IsExpression, bool IsCurrent, bool IsCoerced, string DataState, string? DataType, int? ContextIndex,
    string? SourceKind, string? Path);

internal sealed record ModelProperty(string Name, string DeclaringType, string PropertyType,
    bool PublicGetter, bool PublicSetter, bool CommandType);

public sealed partial class WindowInspection
{
    private sealed record ContextStep(DependencyObject Node, DependencyObject? Parent,
        object? Data, ValueSource Source, BindingExpressionBase? Binding);

    // The visual parent of a content control's child can have an unrelated DataContext.
    // Prefer the logical parent. Template children may have only a visual parent.
    private (DependencyObject? Parent, string Kind) ContextParent(DependencyObject node)
    {
        if (ReferenceEquals(node, window)) return (null, "Window");
        if (LogicalTreeHelper.GetParent(node) is { } logical) return (logical, "Logical");
        if (node is Visual)
        {
            var parent = node;
            for (var i = 0; i < MaxDepth; i++)
            {
                parent = VisualTreeHelper.GetParent(parent);
                if (parent == null) break;
                if (parent is FrameworkElement) return (parent, "Visual");
            }
        }
        return (null, "Unknown");
    }

    private static ContextStep CaptureContext(DependencyObject node, DependencyObject? parent)
    {
        var dp = FrameworkElement.DataContextProperty;
        var data = node.GetValue(dp);
        var source = DependencyPropertyHelper.GetValueSource(node, dp);
        BindingExpressionBase? binding = null;
        if (source.IsExpression) StoredBinding.TryRead(node, dp, out binding);
        return new(node, parent, data, source, binding);
    }

    private ViewModelInfo? ReadViewModel(DependencyObject element, string? propertyName, CancellationToken token,
        out string? error)
    {
        error = "ContextUnavailable";
        var contexts = new List<ContextEntry>();
        var steps = new List<ContextStep>();
        var indices = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var seen = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        for (DependencyObject? node = element; node != null;)
        {
            token.ThrowIfCancellationRequested();
            if (node is not (FrameworkElement or FrameworkContentElement) || node is PasswordBox ||
                node is Window && !ReferenceEquals(node, window) || !seen.Add(node)) return null;
            if (steps.Count >= MaxDepth)
            {
                error = "ViewModelLimit";
                return null;
            }

            var (parent, kind) = ContextParent(node);
            if (parent == null && !ReferenceEquals(node, window)) return null;
            var step = CaptureContext(node, parent);
            if (ReferenceEquals(step.Data, BindingOperations.DisconnectedSource))
            {
                error = "StaleElement";
                return null;
            }
            var name = node.ReadLocalValue(FrameworkElement.NameProperty) as string ?? "";
            var type = node.GetType().Name;
            var dataType = step.Data?.GetType();
            var display = dataType == null ? null : ModelType(dataType);
            if (name.Length > 128 || type.Length > 128 || display?.Length > 512)
            {
                error = "ViewModelLimit";
                return null;
            }
            int? index = null;
            if (step.Data != null)
            {
                indices.TryAdd(step.Data, steps.Count);
                index = indices[step.Data];
            }
            var binding = (step.Binding as BindingExpression)?.ParentBinding;
            var path = binding?.Path?.Path;
            var sourceKind = binding != null ? BindingSourceKind(binding) :
                step.Binding is MultiBindingExpression ? "MultiBinding" :
                step.Binding is PriorityBindingExpression ? "PriorityBinding" :
                step.Source.IsExpression ? "Unknown" : null;
            contexts.Add(new(type, name, kind, step.Source.BaseValueSource.ToString(),
                step.Source.IsExpression, step.Source.IsCurrent, step.Source.IsCoerced,
                step.Data == null ? "Null" : "Present", display, index, sourceKind,
                BindingSelection.SimplePath(path) ? path : null));
            steps.Add(step);
            node = parent;
        }

        var properties = new List<ModelProperty>();
        bool truncated = false;
        if (steps[0].Data is { } model)
        {
            // CLR declarations only. Avoid TypeDescriptor, attribute construction and property access.
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var members = model.GetType().GetProperties(flags);
            foreach (var property in members.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (propertyName != null && property.Name != propertyName || property.GetIndexParameters().Length != 0)
                    continue;
                if (properties.Count == MaxElements)
                {
                    truncated = true;
                    break;
                }
                var owner = ModelType(property.DeclaringType!);
                var type = property.PropertyType;
                if (owner.Length > 512 || property.Name.Length > 512 || type.Name.Length > 128)
                {
                    error = "ViewModelLimit";
                    return null;
                }
                properties.Add(new(property.Name, owner, type.Name,
                    property.GetMethod?.IsPublic == true, property.SetMethod?.IsPublic == true,
                    typeof(ICommand).IsAssignableFrom(type)));
            }
        }

        foreach (var step in steps)
        {
            token.ThrowIfCancellationRequested();
            var (parent, _) = ContextParent(step.Node);
            var current = CaptureContext(step.Node, parent);
            if (!ReferenceEquals(current.Parent, step.Parent) || !ReferenceEquals(current.Data, step.Data) ||
                !ReferenceEquals(current.Binding, step.Binding) || !step.Source.Equals(current.Source))
            {
                error = "StaleElement";
                return null;
            }
        }
        error = null;
        return new(contexts, properties, truncated);
    }

    private static string ModelType(Type type)
    {
        if (type.IsGenericType) type = type.GetGenericTypeDefinition();
        return type.FullName ?? type.Name;
    }
}
