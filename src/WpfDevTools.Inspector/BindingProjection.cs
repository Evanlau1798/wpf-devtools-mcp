using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace WpfDevTools.Inspector;

internal sealed record ButtonField(Type Owner, string Name, Func<DependencyProperty> Resolve)
{
    internal string Qualified => Owner.FullName + "." + Name;
    internal string Operation => "bindings." + Name;

    internal static readonly ButtonField[] All =
    [
        new(typeof(ButtonBase), nameof(ButtonBase.Command), () => ButtonBase.CommandProperty),
        new(typeof(ButtonBase), nameof(ButtonBase.CommandParameter), () => ButtonBase.CommandParameterProperty),
        new(typeof(ContentControl), nameof(ContentControl.Content), () => ContentControl.ContentProperty),
        new(typeof(UIElement), nameof(UIElement.IsEnabled), () => UIElement.IsEnabledProperty),
        new(typeof(UIElement), nameof(UIElement.Visibility), () => UIElement.VisibilityProperty),
        new(typeof(FrameworkElement), nameof(FrameworkElement.Width), () => FrameworkElement.WidthProperty)
    ];

    internal static ButtonField? Find(string? name) =>
        All.FirstOrDefault(field => name == field.Name || name == field.Qualified);
}

internal static class BindingStorage
{
    internal static bool SimplePath(string? path) =>
        path is { Length: > 0 and <= 128 } &&
        path.Split('.').All(part => part.Length > 0 && !char.IsDigit(part[0]) &&
            part.All(c => char.IsLetterOrDigit(c) || c == '_'));

    // Null asks the modern inspector to continue with its version-specific style lookup.
    internal static bool? Local(DependencyObject target, DependencyProperty property,
        out BindingExpressionBase? binding, out ValueSource source)
    {
        binding = null;
        source = DependencyPropertyHelper.GetValueSource(target, property);
        if (!source.IsExpression) return true;
        if (source.BaseValueSource == BaseValueSource.Local)
        {
            if (source.IsCurrent) return false;
            binding = target.ReadLocalValue(property) as BindingExpressionBase;
            return binding != null;
        }
        return null;
    }
}

public sealed partial class WindowInspection
{
    private static string BindingSourceKind(Binding binding) =>
        binding.ElementName != null ? "ElementName" :
        binding.RelativeSource is { } relative ? "RelativeSource." + relative.Mode :
        binding.Source != null ? "Source" : "ImplicitOrUnknown";

    private static bool Append(BindingExpressionBase expression, List<BindingPart> parts,
        int? parent, bool? active, bool focused, ref int remaining)
    {
        if (remaining-- <= 0) return false;
        if (expression is MultiBindingExpression many && many.BindingExpressions.Count > remaining ||
            expression is PriorityBindingExpression groupBinding && groupBinding.BindingExpressions.Count > remaining)
            return false;
        var index = parts.Count;
        var status = expression.Status.ToString();
        var invalid = expression.HasValidationError;
        switch (expression)
        {
            case BindingExpression single:
                var binding = single.ParentBinding;
                var path = binding.Path?.Path;
                bool simple = BindingStorage.SimplePath(path);
                var source = BindingSourceKind(binding);
#if !NETFRAMEWORK
                var resolution = simple && focused ? StoredPath.Read(single, path!, active) : null;
#endif
                parts.Add(new(parent, "Binding", status, invalid, active, binding.Mode.ToString(),
                    binding.UpdateSourceTrigger.ToString(), binding.Converter != null, source,
                    simple ? path : null, simple ? "MemberPath" : path == null ? "Unspecified" : "Withheld"
#if !NETFRAMEWORK
                    , resolution?.State, resolution?.UsingFallback, resolution?.Segments
#endif
                ));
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
