using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record ViewModelInfo(IReadOnlyList<ContextEntry> Chain,
    IReadOnlyList<ModelProperty> Properties, bool PropertiesTruncated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextCursor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReadOffer? Offer = null);

internal sealed record ContextEntry(string Type, string Name, string ParentKind, string BaseSource,
    bool IsExpression, bool IsCurrent, bool IsCoerced, string DataState, string? DataType, int? ContextIndex,
    string? SourceKind, string? Path);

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

    private readonly ModelPages modelPages = new();

    private ViewModelInfo? ReadViewModel(DependencyObject element, string? id, PropertyQuery query,
        CancellationToken token, out string? error)
    {
        ClearModelRead();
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
            var display = dataType == null ? null : ModelProperty.ModelType(dataType);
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

        var properties = modelPages.Read(element, steps[0].Data, query.PropertyName, query.Cursor, token,
            out var next, out bool stale);
        if (properties == null)
        {
            error = stale ? "StaleCursor" : "ViewModelLimit";
            return null;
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
        ModelReadOffer? offer = null;
        if (id != null && query.PropertyName != null && query.Cursor == null &&
            element is FrameworkElement field && steps[0].Data is not PasswordBox &&
            properties.Length == 1 && next == null && !RequiresCustomChildren(id) &&
            TreeRoot(id) is { } address && ReferenceEquals(ResolveVisual(address, visible: true), field))
        {
            offer = valueReader.Prepare(steps[0].Data, query.PropertyName);
            if (offer != null) readSelection = (id, new DataContextWatch(field));
        }
        return new(contexts, properties, next != null, next, offer);
    }

    private readonly ModelValueReader valueReader = new();
    private (string Id, DataContextWatch Watch)? readSelection;

    private void ClearModelRead()
    {
        valueReader.Clear();
        readSelection?.Watch.Dispose();
        readSelection = null;
    }

    private bool TryReadContext(string id, Func<bool> peer, CancellationToken token, out object? model,
        out Func<bool> current)
    {
        current = null!;
        model = null;
        if (readSelection is not { } selection || id != selection.Id || RequiresCustomChildren(id) ||
            TreeRoot(id) is not { } address ||
            ResolveVisual(address, visible: true) is not FrameworkElement field)
            return false;
        var context = field.DataContext;
        model = context;
        current = () => !token.IsCancellationRequested && peer() && selection.Watch.Matches(field) &&
            TreeRoot(id) is { } path && ReferenceEquals(ResolveVisual(path, visible: true), field) &&
            ReferenceEquals(context, field.DataContext) && selection.Watch.Matches(field);
        return true;
    }

    internal ModelReading ReadModelProperty(string id, ModelReadRequest request, Func<bool> peer, CancellationToken token)
    {
        window.VerifyAccess();
        bool keep = false;
        try
        {
            if (!TryReadContext(id, peer, token, out var model, out var current)) return new("StaleRead");
            var result = valueReader.Read(model, request, current);
            keep = result.WriteId != null;
            return result;
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return new("ReadInterrupted");
        }
        finally { if (!keep) ClearModelRead(); }
    }

    internal ModelEditResult EditModelProperty(string id, ModelEditRequest request, Func<bool> peer, CancellationToken token)
    {
        window.VerifyAccess();
        try
        {
            return TryReadContext(id, peer, token, out var model, out var current)
                ? valueReader.Edit(model, request, current)
                : new(request.WriteId, request.PropertyName, "StaleWrite");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return new(request.WriteId, request.PropertyName, "WriteInterrupted");
        }
        finally { ClearModelRead(); }
    }
}
