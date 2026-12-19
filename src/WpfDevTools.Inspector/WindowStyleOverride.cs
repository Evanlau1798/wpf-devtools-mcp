using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;

namespace WpfDevTools.Inspector;

public sealed partial class WindowInspection
{
    private sealed record Variant(WeakReference<FrameworkElement> Owner, DependencyProperty Property);
    private static readonly ConditionalWeakTable<Style, Variant> Variants = new();

    // A weak marker lives as long as the applied variant. The original is already
    // retained by BasedOn. Never infer ownership just from equal setter values.
    private static Style? LocalStyle(FrameworkElement node)
    {
        var source = DependencyPropertyHelper.GetValueSource(node, FrameworkElement.StyleProperty);
        return source is { BaseValueSource: BaseValueSource.Local, IsAnimated: false, IsExpression: false,
                IsCoerced: false, IsCurrent: false } &&
            StoredValue.Get(node, FrameworkElement.StyleProperty) is Style { IsSealed: true } style &&
            style.GetType() == typeof(Style) && ReferenceEquals(style, StyleCache?.GetValue(node)) ? style : null;
    }

    private static string? StyleOperation(FrameworkElement node, Style? style, DependencyProperty property,
        PropertySource reading)
    {
        if (style == null) return null;
        if (Variants.TryGetValue(style, out var applied))
            return applied.Property == property && applied.Owner.TryGetTarget(out var owner) &&
                ReferenceEquals(node, owner) ? "restore" : null;

        if (reading.BaseSource != "Style" || reading.Value is not { } displayed ||
            Setters?.GetValue(style) is not SetterBaseCollection { Count: <= 512 } setters ||
            style.TargetType.GetType() != typeof(object).GetType()) return null;
        bool found = false;
        foreach (var item in setters)
        {
            if (item is not Setter setter || setter.Property != property) continue;
            if (found || setter.TargetName != null || RawSetter?.GetValue(setter) is not { } value ||
                value.GetType() != property.PropertyType ||
                LocalValues.LayoutValue(value).Item2 is not { } scalar || !JsonElement.DeepEquals(scalar, displayed))
                return null;
            found = true;
        }
        return found ? "apply" : null;
    }

    private static Style? PrepareStyle(FrameworkElement node, LocalSelection scope, string action,
        PropertySource live, object? proposed)
    {
        if (scope.Before.StyleAction != action || scope.Style == null || !scope.Style.TryGetTarget(out var style) ||
            !ReferenceEquals(style, LocalStyle(node)) ||
            StyleOperation(node, style, scope.Property.Id, live) != action) return null;
        if (action == "restore") return style.BasedOn;

        var next = new Style(style.TargetType, style);
        next.Setters.Add(new Setter(scope.Property.Id, proposed));
        next.Seal();
        Variants.Add(next, new(new(node), scope.Property.Id));
        return next;
    }
}
