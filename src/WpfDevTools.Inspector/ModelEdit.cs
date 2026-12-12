using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WpfDevTools.Inspector;

// JSON numbers can lose precision in the host. The decimal tag preserves scale and the sign of zero.
internal static class ModelDecimal
{
    internal static string Format(decimal number)
    {
        var text = number.ToString(CultureInfo.InvariantCulture);
        return number == 0m && decimal.IsNegative(number) ? "-" + text : text;
    }

    internal static decimal? Parse(string? text) =>
        text is { Length: > 0 and <= 31 } &&
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var number) && Format(number) == text ? number : null;

    internal static decimal? Tagged(JsonElement input)
    {
        var fields = input.EnumerateObject();
        if (!fields.MoveNext() || !fields.Current.NameEquals("decimal")) return null;
        var value = fields.Current.Value;
        return !fields.MoveNext() && value.ValueKind == JsonValueKind.String ? Parse(value.GetString()) : null;
    }
}

internal sealed record ModelEditRequest(string WriteId, string PropertyName, JsonElement ExpectedValue, JsonElement Value)
{
    internal bool Valid(string? type = null) => ModelPages.Key(WriteId) &&
        PropertyName is { Length: > 0 and <= 512 } && !string.IsNullOrWhiteSpace(PropertyName) &&
        TryValues(out _, out var next) && (type == null || type == next!.GetType().Name);

    internal bool TryValues(out object? expected, out object? value)
    {
        expected = Scalar(ExpectedValue);
        value = Scalar(Value);
        return expected != null && expected.GetType() == value?.GetType();
    }

    private static object? Scalar(JsonElement input) => input.ValueKind switch
    {
        JsonValueKind.Number when input.TryGetInt32(out int number) => number,
        JsonValueKind.True or JsonValueKind.False => input.GetBoolean(),
        JsonValueKind.Object => ModelDecimal.Tagged(input),
        _ => null
    };
}

internal sealed record ModelEditResult(string WriteId, string PropertyName, string Status)
{
    internal string Setter() => Status switch
    {
        "Matched" or "ReadbackDiffers" or "ReadbackInterrupted" or "ReadbackFailed" => "Returned",
        "SetterThrew" => "Threw",
        "WriteInterrupted" => "Unknown",
        _ => "NotStarted"
    };

    internal bool Valid(ModelEditRequest request) =>
        WriteId == request.WriteId && PropertyName == request.PropertyName &&
        Status is "StaleWrite" or "ValueChanged" or "GetterFailed" or "CheckInterrupted" or
            "SetterThrew" or "WriteInterrupted" or "ReadbackInterrupted" or "ReadbackFailed" or "ReadbackDiffers" or "Matched";
}

internal sealed partial class ModelValueReader
{
    // An observation identifies an instance and a reported primitive. It is not an atomic business version.
    private sealed record Observation(string Id, long Started, Pending Source, object Value);
    private Observation? observation;

    private string? OfferEdit(Pending slot, object value)
    {
        if (slot.Property.SetMethod is not { IsPublic: true } setter || slot.Property.DeclaringType!.IsValueType ||
            setter.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.FullName == typeof(IsExternalInit).FullName))
            return null;
        observation = new(Guid.NewGuid().ToString("N"), Environment.TickCount64, slot, value);
        return observation.Id;
    }

    private static bool SameValue(object expected, object? actual) =>
        expected is decimal d ? actual is decimal value && ModelDecimal.Format(d) == ModelDecimal.Format(value)
            : expected.Equals(actual);

    internal ModelEditResult Edit(object? model, ModelEditRequest request, Func<bool> current)
    {
        var entry = observation;
        observation = null;
        ModelEditResult Report(string status) => new(request.WriteId, request.PropertyName, status);
        if (entry == null || entry.Id != request.WriteId || entry.Source.Property.Name != request.PropertyName ||
            !entry.Source.Model.TryGetTarget(out var target) || !ReferenceEquals(target, model) ||
            !request.TryValues(out var expected, out var desired) || !SameValue(entry.Value, expected) ||
            !current() || Environment.TickCount64 - entry.Started >= 60_000)
            return Report("StaleWrite");

        var member = entry.Source.Property;
        string failure = "GetterFailed";
        try
        {
            var before = member.GetValue(target);
            if (!current() || Environment.TickCount64 - entry.Started >= 60_000) return Report("CheckInterrupted");
            if (!SameValue(entry.Value, before)) return Report("ValueChanged");
            failure = "SetterThrew";
            member.SetValue(target, desired);
            failure = "ReadbackInterrupted";
            if (!current()) return Report("ReadbackInterrupted");
            failure = "ReadbackFailed";
            var after = member.GetValue(target);
            if (!current()) return Report("ReadbackInterrupted");
            return Report(SameValue(desired!, after) ? "Matched" : "ReadbackDiffers");
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return Report(failure);
        }
    }
}
