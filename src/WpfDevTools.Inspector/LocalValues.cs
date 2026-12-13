using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace WpfDevTools.Inspector;

internal sealed record PropertyChange(string PropertyName, string ChangeId, JsonElement ExpectedValue,
    bool Clear, JsonElement? Value, string? StyleAction = null)
{
    internal bool Valid() => ModelPages.Key(ChangeId) && PropertyName is { Length: > 0 and <= 512 } &&
        !string.IsNullOrWhiteSpace(PropertyName) && Scalar(ExpectedValue) &&
        (StyleAction == null || !Clear && StyleAction is "apply" or "restore") &&
        (Clear || StyleAction == "restore" ? !Value.HasValue : Value is { } proposed && Scalar(proposed));

    private static bool Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetRawText().Length <= 64,
        JsonValueKind.String => value.GetString()!.Length <= 32,
        JsonValueKind.True or JsonValueKind.False => true,
        _ => false
    };

    internal bool Matches(PropertySource report)
    {
        if (report.Value is not { } actual) return false;
        if (StyleAction == "restore") return true;
        if (Clear) return report.BaseSource != "Local";
        return report.BaseSource == (StyleAction == "apply" ? "Style" : "Local") &&
            report is { IsExpression: false, IsAnimated: false, IsCoerced: false, IsCurrent: false } &&
            Value is { } desired && JsonElement.DeepEquals(actual, desired);
    }

    internal PropertyChanged Report(string status) => new(this, status);
}

internal sealed record PropertyChanged(PropertyChange Request, string Status, PropertySource? After = null)
{
    internal bool Valid(PropertyChange request, PropertySource original) =>
        Request.PropertyName == request.PropertyName && Request.ChangeId == request.ChangeId &&
        Request.StyleAction == request.StyleAction && Request.Clear == request.Clear && JsonElement.DeepEquals(request.ExpectedValue, Request.ExpectedValue) &&
        (request.Clear || request.StyleAction == "restore" ? !Request.Value.HasValue : request.Value is { } x && Request.Value is { } y &&
            JsonElement.DeepEquals(x, y)) && Status switch
        {
            "StaleChange" or "InvalidPropertyValue" or "NoLocalValue" or "ChangeThrew" or
                "ChangeInterrupted" or "ChangedDuringEdit" => After == null,
            "Matched" => After is { ChangeId: null, PropertyType: null, StyleAction: null } &&
                (request.StyleAction == null || request.StyleAction == original.StyleAction) && After.Owner == original.Owner &&
                After.PropertyName == original.PropertyName && request.Matches(After) &&
                (!request.Clear || original.BaseSource == "Local") && LocalValues.ValidReadback(After, original.PropertyType!),
            _ => false
        };
}

// The caller cannot name an arbitrary type, type converter or validation callback.
internal static class LocalValues
{
    // Restoring an owned variant replaces Style, never the property it sets.
    internal static bool Allows(PropertySource source, string? action) =>
        source.Value != null && (action == "restore" ||
            source is { IsExpression: false, IsAnimated: false, IsCoerced: false, IsCurrent: false });

    internal static bool Supports(DependencyProperty dp) =>
        dp == FrameworkElement.WidthProperty || dp == FrameworkElement.HeightProperty ||
        dp == FrameworkElement.MinWidthProperty || dp == FrameworkElement.MinHeightProperty ||
        dp == FrameworkElement.MaxWidthProperty || dp == FrameworkElement.MaxHeightProperty ||
        dp == FrameworkElement.HorizontalAlignmentProperty || dp == FrameworkElement.VerticalAlignmentProperty ||
        dp == UIElement.ClipToBoundsProperty || dp == UIElement.SnapsToDevicePixelsProperty ||
        dp == FrameworkElement.UseLayoutRoundingProperty || dp == Grid.RowProperty || dp == Grid.ColumnProperty ||
        dp == Grid.RowSpanProperty || dp == Grid.ColumnSpanProperty || dp == Panel.ZIndexProperty;

    internal static bool ValidReadback(PropertySource source, string type) =>
        Enum.IsDefined(typeof(BaseValueSource), source.BaseSource) && source.BaseSource != "Unknown" &&
        source.Value is { } raw && Parse(type, raw) is { } value && source.ValueState == WpfProperty.Scalar(value).Item1;

    internal static object? Parse(string type, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number when type == "Int32" && value.TryGetInt32(out var i): return i;
            case JsonValueKind.Number when type == "Double" && value.TryGetDouble(out var d) && double.IsFinite(d):
                return JsonElement.DeepEquals(value, JsonSerializer.SerializeToElement(d)) ? d : null;
            case JsonValueKind.True or JsonValueKind.False when type == "Boolean": return value.GetBoolean();
            case JsonValueKind.String when type == "Double":
                return value.GetString() switch { "NaN" => double.NaN, "PositiveInfinity" => double.PositiveInfinity, _ => null };
            case JsonValueKind.String when type == "HorizontalAlignment":
                return Named<HorizontalAlignment>(value.GetString()!);
            case JsonValueKind.String when type == "VerticalAlignment":
                return Named<VerticalAlignment>(value.GetString()!);
            default: return null;
        }
    }

    private static object? Named<T>(string name) where T : struct, Enum =>
        Enum.TryParse<T>(name, out var value) && Enum.IsDefined(value) && value.ToString() == name ? value : null;
}
