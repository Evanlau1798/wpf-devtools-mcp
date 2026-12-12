using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

internal sealed record BindingObservation(string BindingStatus, string? BindingPath, string? VisibleText,
    string TextState, bool SourceReadAvailable = false)
{
    public bool SourceEvaluated => false;
}

internal sealed class BindingSelection
{
    private readonly WeakReference<BindingExpression> expression;
    private readonly WeakReference<object>? source;
    private readonly BindingStatus initialStatus;
    internal bool MetadataOnly { get; }

    private readonly TimeProvider clock;
    private long? offeredAt;
    private bool consumed;

    internal BindingSelection(BindingExpression binding, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        expression = new(binding);
        initialStatus = binding.Status;
        var row = binding.ResolvedSource;
        if (row != null) source = new(row);
        // Different rows can share the same unresolved source on a broken path.
        MetadataOnly = initialStatus != BindingStatus.Active || row == null ||
            ReferenceEquals(row, DependencyProperty.UnsetValue);
    }

    internal bool IsCurrent(FrameworkElement field)
    {
        var property = field is ButtonBase ? ButtonBase.CommandProperty : TextBlock.TextProperty;
        if (!expression.TryGetTarget(out var binding) ||
            !ReferenceEquals(binding, BindingOperations.GetBindingExpression(field, property)) ||
            field is TextBlock && binding.Status != initialStatus)
            return false;
        return source == null ? binding.ResolvedSource == null :
            source.TryGetTarget(out var row) && ReferenceEquals(row, binding.ResolvedSource);
    }

    internal CommandBindingInfo? ReadCommand(ButtonBase button)
    {
        if (!IsCurrent(button) || !expression.TryGetTarget(out var binding)) return null;
        string? path = binding.ParentBinding.Path?.Path;
        return new(binding.Status.ToString(), SimplePath(path) ? path : null,
            button.GetValue(ButtonBase.CommandProperty) != null);
    }

    internal BindingObservation? Read(Window window, TextBlock field, bool offerSourceRead = true)
    {
        offeredAt = null;
        if (!IsCurrent(field) || !expression.TryGetTarget(out var binding)) return null;
        var status = binding.Status;
        string? path = binding.ParentBinding.Path?.Path;
        if (!SimplePath(path))
            return new(status.ToString(), null, null, "UnsupportedPath");
        if (MetadataOnly)
            return new(status.ToString(), path, null, "UnresolvedSource");
        if (!HasLayout(window, field))
            return new(status.ToString(), path, null, "LayoutUnavailable");

        // Read only the existing target DP. Never traverse the source, call
        // UpdateTarget, inspect validation errors or format an application object.
        string? text = field.GetValue(TextBlock.TextProperty) as string;
        if (text is not { Length: <= 256 })
            return new(status.ToString(), path, null, "Unavailable");
        bool available = offerSourceRead && !consumed && source != null && source.TryGetTarget(out var row) &&
            NumberRead.Find(binding, row) != null;
        if (available) offeredAt = clock.GetTimestamp();
        return new(status.ToString(), path, text, "TargetValue", available);
    }

    internal NumberRead ReadNumber(Window window, TextBlock field, CancellationToken cancellation)
    {
        if (consumed) return new("SourceReadConsumed");
        if (offeredAt is not { } time || clock.GetElapsedTime(time) >= TimeSpan.FromMinutes(1) ||
            !expression.TryGetTarget(out var binding) || binding.Status != BindingStatus.Active ||
            source == null || !source.TryGetTarget(out var row) || !IsCurrent(field) ||
            !HasLayout(window, field) || NumberRead.Find(binding, row) is not { } property)
            return new("Unsupported");
        // All operations run on the owning Dispatcher. Consume before calling
        // application code, including a getter which may throw or reenter.
        cancellation.ThrowIfCancellationRequested();
        consumed = true;
        var result = NumberRead.Invoke(property, row);
        cancellation.ThrowIfCancellationRequested();
        return binding.Status == BindingStatus.Active && HasLayout(window, field)
            ? result : new("StaleElement");
    }

    internal static bool SimplePath(string? path) =>
        path is { Length: > 0 and <= 128 } &&
        path.Split('.').All(part => part.Length > 0 && !char.IsDigit(part[0]) &&
            part.All(c => char.IsLetterOrDigit(c) || c == '_'));

    private static bool HasLayout(Window window, TextBlock field)
    {
        if (field.Foreground is not SolidColorBrush { Color.A: > 0, Opacity: > 0 } ||
            field.TextTrimming != TextTrimming.None)
            return false;
        if (!field.IsArrangeValid || !field.IsMeasureValid || field.ActualHeight <= 0 || field.ActualWidth <= 0)
            return false;
        var bounds = new Rect(field.RenderSize);
        for (Visual? current = field; current != null; current = VisualTreeHelper.GetParent(current) as Visual)
        {
            if (current is not UIElement element || !element.IsVisible || element.Opacity <= 0 ||
                !element.IsArrangeValid || VisualTreeHelper.GetOpacityMask(element) != null)
                return false;
            var box = element == field ? bounds : field.TransformToAncestor(element).TransformBounds(bounds);
            if (box.IsEmpty || box.Width <= 0 || box.Height <= 0 ||
                (element == window || element.ClipToBounds) && !new Rect(element.RenderSize).Contains(box))
                return false;
            if (VisualTreeHelper.GetClip(element) is Geometry clip &&
                clip.FillContainsWithDetail(new RectangleGeometry(box)) != IntersectionDetail.FullyContains)
                return false;
            if (element == window) return window.WindowState != WindowState.Minimized;
        }
        return false;
    }
}
