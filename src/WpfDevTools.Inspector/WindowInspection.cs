using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

public sealed record ButtonReference(string ElementId, string Name, string Location);

public sealed record ButtonSummary(IReadOnlyList<ButtonReference> Elements, bool Truncated);

/// <summary>One already authorized window on its owning dispatcher. IDs only identify
/// entries in the most recent summary. Authorization belongs to the caller.</summary>
public sealed class WindowInspection(Window window)
{
    private const int MaxNodes = 2048;
    private const int MaxDepth = 64;
    private const int MaxElements = 64;
    private readonly Dictionary<string, Selection> selections = new(StringComparer.Ordinal);

    public ButtonSummary Summarize(CancellationToken cancellation = default)
        => Summarize(false, cancellation);

    internal ButtonSummary Summarize(bool boundText, CancellationToken cancellation = default)
    {
        window.VerifyAccess();
        selections.Clear();
        cancellation.ThrowIfCancellationRequested();
        if (!Available(window) || PresentationSource.FromVisual(window)?.RootVisual != window)
            return new([], true);

        var result = new List<ButtonReference>();
        var pending = new Dictionary<string, Selection>(StringComparer.Ordinal);
        var path = new List<Step>();
        int visited = 0;
        bool complete = Visit(window);
        cancellation.ThrowIfCancellationRequested();
        foreach (var pair in pending)
            selections.Add(pair.Key, pair.Value);
        return new(result, !complete);

        bool Visit(DependencyObject current)
        {
            cancellation.ThrowIfCancellationRequested();
            if (++visited > MaxNodes || path.Count > MaxDepth)
                return false;
            if (!Available(current))
                return true;

            if (current is FrameworkElement element && NameOf(element) is { Length: > 0 and <= 128 } name &&
                (boundText ? element is TextBlock : element is Button))
            {
                var binding = element is TextBlock text
                    ? BindingOperations.GetBindingExpression(text, TextBlock.TextProperty) : null;
                if (!boundText || binding != null)
                {
                    if (result.Count == MaxElements)
                        return false;
                    var id = Guid.NewGuid().ToString("N");
                    result.Add(new(id, name, string.Join('.', path.Select(p => p.Index))));
                    pending.Add(id, new(name, path.ToArray(),
                        element.DataContext is object row ? new WeakReference<object>(row) : null,
                        binding == null ? null : new TextSelection(binding)));
                }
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

    public EnabledObservation InspectButton(string elementId, CancellationToken cancellation = default)
    {
        window.VerifyAccess();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (selections.TryGetValue(elementId, out var selected) && Resolve(selected) is Button button)
            {
                cancellation.ThrowIfCancellationRequested();
                var report = ButtonInspection.Read(window, button);
                cancellation.ThrowIfCancellationRequested();
                if (ReferenceEquals(button, Resolve(selected)))
                {
                    cancellation.ThrowIfCancellationRequested();
                    return report;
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

    internal BindingObservation? InspectText(string elementId, CancellationToken cancellation = default)
    {
        window.VerifyAccess();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (selections.TryGetValue(elementId, out var selected) &&
                selected.Text is { } text && Resolve(selected) is TextBlock field)
            {
                var result = text.Read(window, field);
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
                selected.Text is { } text && Resolve(selected) is TextBlock field && text.IsCurrent(field))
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

    private static string? NameOf(FrameworkElement element) =>
        element.ReadLocalValue(FrameworkElement.NameProperty) as string;

    private static bool Available(DependencyObject current) =>
        current is not PasswordBox &&
        current is not UIElement { IsVisible: false } &&
        current is not UIElement { Opacity: <= 0 } &&
        current is not FrameworkElement { IsLoaded: false };

    private sealed record Step(int Index, WeakReference<DependencyObject> Instance);
    private sealed record Selection(string Name, Step[] Path, WeakReference<object>? Context, TextSelection? Text);
}
