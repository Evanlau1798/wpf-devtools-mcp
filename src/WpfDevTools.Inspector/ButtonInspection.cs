using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfDevTools.Inspector;

public enum ObservationStatus { Observed, Incomplete, StaleTarget }

public sealed record EnabledValue(int Depth, string? Name, bool Effective,
    BaseValueSource Source, bool IsExpression, bool IsCoerced, bool IsCurrent, bool IsAnimated, bool? LocalValue);

public sealed record CommandBindingInfo(string Status, string? Path, bool HasCommand);

public sealed record EnabledObservation(ObservationStatus Status, IReadOnlyList<EnabledValue> Path)
{
    public CommandBindingInfo? CommandBinding { get; init; }
    public bool CommandEvaluated => false;
}

public static class ButtonInspection
{
    private const int MaxElements = 32;

    // The caller resolves the authorized live instance on the owning dispatcher.
    // This is evidence about IsEnabled only. It does not establish click readiness.
    public static EnabledObservation Read(Window scope, ButtonBase target)
    {
        scope.VerifyAccess();
        target.VerifyAccess();
        if (!target.IsLoaded || PresentationSource.FromVisual(target)?.RootVisual != scope)
            return new(ObservationStatus.StaleTarget, []);

        var path = new List<EnabledValue>();
        FrameworkElement current = target;
        while (path.Count < MaxElements)
        {
            path.Add(Observe(current, path.Count));
            if (path[path.Count - 1].Effective || current == scope)
                return new(ObservationStatus.Observed, path);

            // An intervening ContentElement can supply the enabled state instead of
            // the visual parent. Stop before attributing it to the wrong branch.
            if (current.Parent is ContentElement ||
                VisualTreeHelper.GetParent(current) is not FrameworkElement parent)
                break;

            current = parent;
        }

        return new(ObservationStatus.Incomplete, path);
    }

    private static EnabledValue Observe(FrameworkElement element, int depth)
    {
        var property = UIElement.IsEnabledProperty;
        bool enabled = element.IsEnabled;
        var value = DependencyPropertyHelper.GetValueSource(element, property);
        var literal = value.BaseValueSource == BaseValueSource.Local &&
            !value.IsExpression && !value.IsCurrent && !value.IsAnimated
                ? element.ReadLocalValue(property) as bool?
                : null;
        var name = element.ReadLocalValue(FrameworkElement.NameProperty) as string;
        return new(depth, name, enabled, value.BaseValueSource, value.IsExpression,
            value.IsCoerced, value.IsCurrent, value.IsAnimated, literal);
    }
}
