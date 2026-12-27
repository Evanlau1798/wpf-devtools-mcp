using System.Text.Json;

namespace WpfDevTools.Inspector;

// The protocol deliberately carries no callback, application value or object graph.
internal sealed record WinUiDefinition(string TargetType, string QualifiedName, JsonElement DefaultValue)
{
    internal static string? Canonical(string? key)
    {
        if (key is null or { Length: > 64 }) return null;
        if (key is "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan") return key;
        var name = key[(key.IndexOf('.') + 1)..];
        var owner = name switch
        {
            "Width" or "Height" or "ActualWidth" or "ActualHeight" or "MinWidth" or "MinHeight" or
                "MaxWidth" or "MaxHeight" or "HorizontalAlignment" or "VerticalAlignment" => "FrameworkElement",
            "Opacity" or "Visibility" or "IsHitTestVisible" => "UIElement",
            "IsEnabled" => "Control",
            "Orientation" => "StackPanel",
            _ => null
        };
        if (owner == null) return null;
        string full = owner + "." + name;
        return key == name || key == full ? full : null;
    }

    internal static bool Boolean(string? key) => Canonical(key) is "Control.IsEnabled" or "UIElement.IsHitTestVisible";

    internal static bool Writable(string? key, bool booleanProperties = false) => Canonical(key) is { } name &&
        (booleanProperties || !Boolean(name)) &&
        name is not ("FrameworkElement.ActualWidth" or "FrameworkElement.ActualHeight");

    internal string Owner => QualifiedName[..QualifiedName.IndexOf('.')];
    internal string Name => QualifiedName[(QualifiedName.IndexOf('.') + 1)..];
    internal bool Attached => Owner == "Grid";
    internal bool ReadOnly => Name is "ActualWidth" or "ActualHeight";
    internal string PropertyType => Name switch
    {
        "IsHitTestVisible" or "IsEnabled" => "Boolean",
        "Visibility" or "Orientation" or "HorizontalAlignment" or "VerticalAlignment" => Name,
        _ => Attached ? "Int32" : "Double"
    };

    internal bool Valid(string? key)
    {
        if (!WinUiMessage.ValidName(TargetType) || QualifiedName == null || QualifiedName != Canonical(key))
            return false;
        string? text = DefaultValue.ValueKind == JsonValueKind.String ? DefaultValue.GetString() : null;
        return PropertyType switch
        {
            "Boolean" => DefaultValue.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "Int32" => DefaultValue.ValueKind == JsonValueKind.Number && DefaultValue.TryGetInt32(out _),
            "Double" => text is "NaN" or "PositiveInfinity" or "NegativeInfinity" ||
                DefaultValue.ValueKind == JsonValueKind.Number && DefaultValue.TryGetDouble(out double n) && double.IsFinite(n),
            "Visibility" => text is "Visible" or "Collapsed",
            "Orientation" => text is "Horizontal" or "Vertical",
            "HorizontalAlignment" => text is "Left" or "Center" or "Right" or "Stretch",
            "VerticalAlignment" => text is "Top" or "Center" or "Bottom" or "Stretch",
            _ => false
        };
    }
}

internal sealed record WinUiLayoutValue(string TargetType, string QualifiedName, JsonElement Value,
    JsonElement AnimationBase, string LocalState, string BindingExpression)
{
    internal bool Valid(string? key) =>
        WinUiDefinition.Writable(key, booleanProperties: true) && LocalState is "Present" or "Unset" &&
        BindingExpression is "Observed" or "Unknown" &&
        new WinUiDefinition(TargetType, QualifiedName, Value).Valid(key) &&
        new WinUiDefinition(TargetType, QualifiedName, AnimationBase).Valid(key);
}

internal sealed partial record WinUiMessage
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? BooleanProperties { get; init; }

    private bool ValidBooleanProperties() => BooleanProperties == null ||
        Method == "connect" && BooleanProperties == true && PropertyMetadata == true &&
        LayoutValues == true && LayoutBindings == true && DataInspection == true && NamedElements == true;
}
