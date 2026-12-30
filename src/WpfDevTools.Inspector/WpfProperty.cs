using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfDevTools.Inspector;

internal sealed record PropertyQuery(string? PropertyName, bool Recursive = false, string? ResourceKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Cursor = null)
{
    internal bool ValidResourceKey => ResourceKey is { Length: <= 256 };

    internal bool Valid(string method, string? elementId)
    {
        if (elementId != null && (elementId.Length != 32 || !Guid.TryParseExact(elementId, "N", out _)))
            return false;
        if (PropertyName != null && (PropertyName.Length is 0 or > 512 || string.IsNullOrWhiteSpace(PropertyName)))
            return false;
        if (Cursor != null && (method != "viewModel" || !ModelPages.Key(Cursor))) return false;
        if (method == "resources") return elementId != null && !Recursive && ValidResourceKey;
        if (ResourceKey != null) return false;
        if (method == "validation") return PropertyName == null && Recursive == (elementId == null);
        if (method == "viewModel") return elementId != null && !Recursive;
        if (method is "styles" or "template" or "triggers" or "layout" or "clipping")
            return elementId != null && !Recursive && PropertyName == null;
        if (method == "xaml") return !Recursive && PropertyName == null;
        if (method == "scope") return !Recursive && PropertyName is not { Length: > 128 };
        return method == "bindings" ||
            method is "source" or "metadata" && !Recursive && PropertyName != null && elementId != null;
    }
}

internal sealed record PropertyResult(string? Error = null, BindingScan? Scan = null,
    PropertySource? Source = null, PropertyDefinition? Metadata = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ViewModelInfo? ViewModel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScopeInfo? Scope = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SnippetNode[]? Xaml = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AppliedStyles? Styles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TemplateSnapshot? Template = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TriggerFact[]? Triggers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ResourceChain? Resources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LayoutFacts? Layout = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClippingFacts? Clipping = null);

internal sealed record PropertySource(string Owner, string PropertyName, string BaseSource,
    bool IsExpression, bool IsAnimated, bool IsCoerced, bool IsCurrent, string ValueState, JsonElement? Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChangeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PropertyType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StyleAction = null);

internal sealed record PropertyDefinition(string Owner, string RegisteredOwner, string PropertyName,
    string TargetType, string PropertyType, bool? Attached, bool ReadOnly, string DefaultState, JsonElement? DefaultValue,
    bool? Inherits, bool? AffectsMeasure, bool? AffectsArrange, bool? AffectsRender, bool? BindsTwoWayByDefault,
    string? DefaultUpdateSourceTrigger, bool? IsNotDataBindable);

// The fixed catalog is only needed if WindowsBase has an unfamiliar layout.
internal static class PropertyCatalog
{
    internal static bool ValidRead(string method, string? name, PropertyResult result)
    {
        if (result.Error != null) return result == new PropertyResult(result.Error);
        if (method == "source" && result.Source is { ChangeId: null, StyleAction: null, PropertyType: null } s &&
            result == new PropertyResult(Source: s) && Enum.IsDefined(typeof(BaseValueSource), s.BaseSource))
            return Matches(s.Owner, s.PropertyName, s.ValueState, s.Value, false);
        if (method == "metadata" && result.Metadata is { } m && result == new PropertyResult(Metadata: m))
            return Matches(m.Owner, m.PropertyName, m.DefaultState, m.DefaultValue, true);
        return false;

        bool Matches(string owner, string field, string state, JsonElement? value, bool metadata)
        {
            var item = Known.FirstOrDefault(p => p.Owner.Name == owner && p.Id.Name == field);
            if (item == null || name != field && name != owner + "." + field &&
                name != item.Owner.FullName + "." + field) return false;
            var type = Nullable.GetUnderlyingType(item.Id.PropertyType) ?? item.Id.PropertyType;
            if (value is not { } raw) return state is "Withheld" or "Null";
            if (state == "NonFinite") return type == typeof(double) && raw.ValueKind == JsonValueKind.String &&
                raw.GetString() is "NaN" or "PositiveInfinity" or "NegativeInfinity";
            if (state != "Value") return false;
            if (type.IsEnum) return raw.ValueKind == JsonValueKind.String && Enum.IsDefined(type, raw.GetString()!);
            if (metadata && raw.ValueKind == JsonValueKind.String && raw.GetString() == "")
                return type.IsAssignableFrom(typeof(string));
            return raw.ValueKind != JsonValueKind.String && LocalValues.Parse(type.Name, raw) != null;
        }
    }

    internal static readonly WpfProperty[] Known =
    [
        new(typeof(UIElement), UIElement.IsEnabledProperty),
        new(typeof(UIElement), UIElement.VisibilityProperty),
        new(typeof(UIElement), UIElement.IsVisibleProperty),
        new(typeof(UIElement), UIElement.OpacityProperty),
        new(typeof(UIElement), UIElement.IsHitTestVisibleProperty),
        new(typeof(UIElement), UIElement.FocusableProperty),
        new(typeof(FrameworkElement), FrameworkElement.DataContextProperty),
        new(typeof(FrameworkElement), FrameworkElement.WidthProperty),
        new(typeof(FrameworkElement), FrameworkElement.HeightProperty),
        new(typeof(FrameworkElement), FrameworkElement.ActualWidthProperty),
        new(typeof(FrameworkElement), FrameworkElement.ActualHeightProperty),
        new(typeof(FrameworkElement), FrameworkElement.MinWidthProperty),
        new(typeof(FrameworkElement), FrameworkElement.MaxWidthProperty),
        new(typeof(FrameworkElement), FrameworkElement.MinHeightProperty),
        new(typeof(FrameworkElement), FrameworkElement.MaxHeightProperty),
        new(typeof(FrameworkElement), FrameworkElement.HorizontalAlignmentProperty),
        new(typeof(FrameworkElement), FrameworkElement.VerticalAlignmentProperty),
        new(typeof(FrameworkElement), FrameworkElement.FlowDirectionProperty),
        new(typeof(FrameworkElement), FrameworkElement.MarginProperty),
        new(typeof(FrameworkElement), FrameworkElement.StyleProperty),
        new(typeof(FrameworkElement), FrameworkElement.TagProperty),
        new(typeof(FrameworkElement), FrameworkElement.ToolTipProperty),
        new(typeof(Control), Control.TemplateProperty),
        new(typeof(Control), Control.ForegroundProperty),
        new(typeof(Control), Control.BackgroundProperty),
        new(typeof(Control), Control.FontSizeProperty),
        new(typeof(TextBlock), TextBlock.ForegroundProperty),
        new(typeof(TextBlock), TextBlock.BackgroundProperty),
        new(typeof(TextBlock), TextBlock.FontSizeProperty),
        new(typeof(TextBlock), TextBlock.TextProperty),
        new(typeof(TextBox), TextBox.TextProperty),
        new(typeof(TextBoxBase), TextBoxBase.IsReadOnlyProperty),
        new(typeof(ContentControl), ContentControl.ContentProperty),
        new(typeof(ContentPresenter), ContentPresenter.ContentProperty),
        new(typeof(ButtonBase), ButtonBase.CommandProperty),
        new(typeof(ButtonBase), ButtonBase.CommandParameterProperty),
        new(typeof(ToggleButton), ToggleButton.IsCheckedProperty),
        new(typeof(ItemsControl), ItemsControl.ItemsSourceProperty),
        new(typeof(Selector), Selector.SelectedItemProperty),
        new(typeof(Selector), Selector.SelectedValueProperty),
        new(typeof(Selector), Selector.SelectedIndexProperty),
        new(typeof(ComboBox), ComboBox.TextProperty),
        new(typeof(RangeBase), RangeBase.ValueProperty),
        new(typeof(RangeBase), RangeBase.MinimumProperty),
        new(typeof(RangeBase), RangeBase.MaximumProperty),
        new(typeof(Grid), Grid.RowProperty, true),
        new(typeof(Grid), Grid.ColumnProperty, true),
        new(typeof(Grid), Grid.RowSpanProperty, true),
        new(typeof(Grid), Grid.ColumnSpanProperty, true),
        new(typeof(Panel), Panel.ZIndexProperty, true),
        new(typeof(Validation), Validation.HasErrorProperty, true)
    ];
}

internal sealed record WpfProperty(Type Owner, DependencyProperty Id, bool? Attached = false)
{
    internal PropertySource Observe(DependencyObject node)
    {
        var source = DependencyPropertyHelper.GetValueSource(node, Id);
        var type = Nullable.GetUnderlyingType(Id.PropertyType) ?? Id.PropertyType;
        // Never read object-typed values, input text, item collections or brush resources.
        var value = type == typeof(Thickness) && LocalValues.FourEdges(Id)
            ? LocalValues.LayoutValue(StoredValue.Get(node, Id))
            : type == typeof(bool) || type == typeof(int) || type == typeof(double) || type.IsEnum
            ? Scalar(StoredValue.Get(node, Id))
#if !NET8_0
            : LayoutPropertyValue.Supports(type) ? LayoutPropertyValue.Present(type, StoredValue.Get(node, Id))
#endif
            : ("Withheld", (JsonElement?)null);
        return new(Owner.Name, Id.Name, source.BaseValueSource.ToString(), source.IsExpression,
            source.IsAnimated, source.IsCoerced, source.IsCurrent, value.Item1, value.Item2);
    }

    internal PropertyDefinition Describe(DependencyObject node)
    {
        var type = node.GetType();
        var metadata = Id.GetMetadata(type);
        var fm = metadata as FrameworkPropertyMetadata;
        var underlying = Nullable.GetUnderlyingType(Id.PropertyType);
        var typeForValue = underlying ?? Id.PropertyType;
        var (state, value) = Id.PropertyType == typeof(Thickness) && LocalValues.FourEdges(Id)
            ? LocalValues.LayoutValue(metadata.DefaultValue)
#if !NET8_0
            : LayoutPropertyValue.Supports(typeForValue) ? LayoutPropertyValue.Present(typeForValue, metadata.DefaultValue)
#endif
            : Scalar(metadata.DefaultValue);
        var propertyType = underlying == null ? typeForValue.Name : typeForValue.Name + "?";
        return new(Owner.Name, Id.OwnerType.Name, Id.Name, type.Name, propertyType, Attached,
            Id.ReadOnly, state, value, fm?.Inherits, fm?.AffectsMeasure, fm?.AffectsArrange,
            fm?.AffectsRender, fm?.BindsTwoWayByDefault, fm?.DefaultUpdateSourceTrigger.ToString(),
            fm?.IsNotDataBindable);
    }

    internal static (string, JsonElement?) Scalar(object? value) => value switch
    {
        null => ("Null", null),
        bool b => ("Value", JsonSerializer.SerializeToElement(b)),
        int i => ("Value", JsonSerializer.SerializeToElement(i)),
        double d when double.IsFinite(d) => ("Value", JsonSerializer.SerializeToElement(d)),
        double d => ("NonFinite", JsonSerializer.SerializeToElement(double.IsNaN(d) ? "NaN" :
            d > 0 ? "PositiveInfinity" : "NegativeInfinity")),
        Visibility or HorizontalAlignment or VerticalAlignment or FlowDirection =>
            ("Value", JsonSerializer.SerializeToElement(((Enum)value).ToString())),
        "" => ("Value", JsonSerializer.SerializeToElement("")),
        _ => ("Withheld", null)
    };
}
