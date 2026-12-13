using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

internal enum SummaryKind { Buttons, BoundText, Commands }

public sealed record ButtonReference(string ElementId, string Name, string Location, string? ControlType = null);

public sealed record ButtonSummary(IReadOnlyList<ButtonReference> Elements, bool Truncated);

/// <summary>One already authorized window on its owning dispatcher. IDs only identify
/// entries in the most recent summary. Authorization belongs to the caller.</summary>
public sealed partial class WindowInspection(Window window)
{
    private const int MaxNodes = 2048;
    private const int MaxDepth = 64;
    private const int MaxElements = 64;
    private readonly Dictionary<string, Selection> selections = new(StringComparer.Ordinal);

    public ButtonSummary Summarize(CancellationToken cancellation = default)
        => Summarize(SummaryKind.Buttons, cancellation);

    internal ButtonSummary Summarize(SummaryKind kind, CancellationToken cancellation = default)
    {
        window.VerifyAccess();
        ClearHighlight();
        ClearWatch();
        ClearDispatch();
        ClearRoute();
        ClearRetention();
        selections.Clear();
        tree.Clear();
        ClearLogicalTree();
        cancellation.ThrowIfCancellationRequested();
        if (!Available(window) || PresentationSource.FromVisual(window)?.RootVisual != window)
            return new([], true);

        var result = new List<ButtonReference>();
        var pending = new Dictionary<string, Selection>(StringComparer.Ordinal);
        var path = new List<Step>();
        int visited = 0;
        bool unresolved = false;
        bool complete = Visit(window);
        cancellation.ThrowIfCancellationRequested();
        foreach (var pair in pending)
            selections.Add(pair.Key, pair.Value);
        return new(result, !complete || unresolved);

        bool Visit(DependencyObject current)
        {
            cancellation.ThrowIfCancellationRequested();
            if (++visited > MaxNodes || path.Count > MaxDepth)
                return false;
            if (!Available(current))
                return true;

            if (current is FrameworkElement element && Match(element, kind, ref unresolved, out var name, out var binding))
            {
                if (result.Count == MaxElements) return false;
                var id = Guid.NewGuid().ToString("N");
                result.Add(new(id, name, string.Join('.', path.Select(p => p.Index)),
                    kind == SummaryKind.Commands ? element.GetType().Name : null));
                pending.Add(id, new(name, path.ToArray(),
                    element.DataContext is object row ? new WeakReference<object>(row) : null,
                    binding == null ? null : new BindingSelection(binding)));
            }

            int count = VisualTreeHelper.GetChildrenCount(current);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(current, i);
                path.Add(new(i, new WeakReference<DependencyObject>(child)));
                if (!Visit(child))
                    return false;
                path.RemoveAt(path.Count - 1);
            }
            return true;
        }
    }

    private static bool Match(FrameworkElement element, SummaryKind kind, ref bool unresolved, out string name,
        out BindingExpression? binding)
    {
        binding = null;
        name = NameOf(element);
        if (name.Length > 128 || name.Length == 0 && kind != SummaryKind.Commands) return false;
        if (kind == SummaryKind.Buttons) return element is Button;
        bool unknown = false;
        binding = kind switch
        {
            SummaryKind.BoundText when element is TextBlock text =>
                StoredBinding.Single(text, TextBlock.TextProperty, out unknown),
            SummaryKind.Commands when element is ButtonBase button =>
                StoredBinding.Single(button, ButtonBase.CommandProperty, out unknown),
            _ => null
        };
        unresolved |= unknown;
        return binding != null;
    }

    public EnabledObservation InspectButton(string elementId, CancellationToken cancellation = default)
    {
        window.VerifyAccess();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (tree.Find(elementId) is { } anchor) return InspectVisualButton(elementId, anchor, cancellation);
            if (selections.TryGetValue(elementId, out var selected) && Resolve(selected) is ButtonBase button)
            {
                cancellation.ThrowIfCancellationRequested();
                var report = ButtonInspection.Read(window, button);
                cancellation.ThrowIfCancellationRequested();
                var command = selected.Binding?.ReadCommand(button);
                if ((selected.Binding == null || command != null && selected.Binding.IsCurrent(button)) &&
                    ReferenceEquals(button, Resolve(selected)))
                {
                    cancellation.ThrowIfCancellationRequested();
                    return report with { CommandBinding = command };
                }
            }
        }
        catch (OperationCanceledException)
        {
            selections.Remove(elementId);
            throw;
        }

        selections.Remove(elementId);
        return new(ObservationStatus.StaleTarget, []);
    }

    internal BindingObservation? InspectText(string elementId, CancellationToken cancellation = default,
        bool offerSourceRead = true)
    {
        window.VerifyAccess();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (selections.TryGetValue(elementId, out var selected) &&
                selected.Binding is { } text && Resolve(selected) is TextBlock field)
            {
                if (text.MetadataOnly) selections.Remove(elementId);
                var result = text.Read(window, field, offerSourceRead);
                cancellation.ThrowIfCancellationRequested();
                if (result != null && ReferenceEquals(field, Resolve(selected)) && text.IsCurrent(field))
                    return result;
            }
        }
        catch (OperationCanceledException)
        {
            selections.Remove(elementId);
            throw;
        }
        selections.Remove(elementId);
        return null;
    }

    internal NumberRead ReadNumber(string elementId, CancellationToken cancellation)
    {
        window.VerifyAccess();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (selections.TryGetValue(elementId, out var selected) &&
                selected.Binding is { } text && Resolve(selected) is TextBlock field && text.IsCurrent(field))
            {
                var result = text.ReadNumber(window, field, cancellation);
                if (selections.TryGetValue(elementId, out var current) && ReferenceEquals(current, selected) &&
                    ReferenceEquals(field, Resolve(selected)) && text.IsCurrent(field))
                    return result;
            }
        }
        catch (OperationCanceledException)
        {
            selections.Remove(elementId);
            throw;
        }
        selections.Remove(elementId);
        return new("StaleElement");
    }

    private FrameworkElement? Resolve(Selection selection)
    {
        if (!Available(window) || PresentationSource.FromVisual(window)?.RootVisual != window)
            return null;

        DependencyObject current = window;
        foreach (var step in selection.Path)
        {
            if (!step.Instance.TryGetTarget(out var instance) ||
                step.Index >= VisualTreeHelper.GetChildrenCount(current) ||
                !ReferenceEquals(instance, VisualTreeHelper.GetChild(current, step.Index)) ||
                !Available(instance))
                return null;
            current = instance;
        }
        if (current is not FrameworkElement element || NameOf(element) != selection.Name)
            return null;

        // Virtualization can reuse a button with a different but value-equal item.
        var context = element.DataContext;
        bool sameRow = selection.Context is null
            ? context is null
            : selection.Context.TryGetTarget(out var prior) && ReferenceEquals(prior, context);
        return sameRow ? element : null;
    }

    private static string NameOf(FrameworkElement element) =>
        element.ReadLocalValue(FrameworkElement.NameProperty) as string ?? string.Empty;

    private static bool Available(DependencyObject current) =>
        current is not PasswordBox &&
        current is not UIElement { IsVisible: false } &&
        current is not UIElement { Opacity: <= 0 } &&
        current is not FrameworkElement { IsLoaded: false };

    private sealed record Step(int Index, WeakReference<DependencyObject> Instance);
    private sealed record Selection(string Name, Step[] Path, WeakReference<object>? Context, BindingSelection? Binding);
}
