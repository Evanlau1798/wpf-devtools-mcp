using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record WatchRequest(string PropertyName, string Action, string? SubscriptionId, long AfterSequence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BindingPartId = null)
{
    internal bool IsBoolean => PropertyName is "IsEnabled" or "IsHitTestVisible";
    internal bool IsVisibility => PropertyName == "Visibility";

    internal bool TryRead(object? effective, out WatchValue value)
    {
        value = effective switch
        {
            bool flag when IsBoolean => new(flag ? 1 : 0),
            double number when !IsBoolean => new(number),
            string name when IsVisibility => new(Visibility: name),
            _ => default
        };
        return Accepts(value);
    }

    internal bool Valid() => BindingPartId == null && (IsBoolean || IsVisibility ||
        PropertyName is "Width" or "Height" or "MinWidth" or "MinHeight" or "MaxWidth" or "MaxHeight" or "Opacity") &&
        ValidCursor();

    internal bool ValidCursor() => Action == "start"
        ? SubscriptionId == null && AfterSequence == 0
        : Action is "read" or "stop" && ModelPages.Key(SubscriptionId) && AfterSequence >= 0;

    // Boolean callbacks can repeat. A transition always flips the previous effective state.
    internal static double FlagAt(double initial, long sequence) => sequence % 2 == 0 ? initial : 1 - initial;

    internal bool Accepts(WatchValue value, bool winUi = false)
    {
        if (IsVisibility)
            return value.Number == null &&
                (value.Visibility is "Visible" or "Collapsed" || !winUi && value.Visibility == "Hidden");
        return value.Visibility == null && value.Number is { } number && PropertyName switch
        {
            "Width" or "Height" => double.IsNaN(number) || double.IsFinite(number) && number >= 0,
            "MaxWidth" or "MaxHeight" => number >= 0,
            "MinWidth" or "MinHeight" => double.IsFinite(number) && number >= 0,
            "Opacity" => double.IsFinite(number),
            _ => IsBoolean && number is 0 or 1
        };
    }
}

// The pipe keeps the existing numeric and Boolean encoding. Visibility uses only exact DP names.
[JsonConverter(typeof(WatchValueConverter))]
internal readonly record struct WatchValue(double? Number = null, string? Visibility = null)
{
    public static implicit operator WatchValue(double value) => new(value);

    internal object JsonValue(bool flag = false) => Visibility is { } name ? name :
        Number is not { } number ? throw new InvalidOperationException("Missing watch value.") :
        flag ? number == 1 : double.IsFinite(number) ? (object)number :
        double.IsNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity";
}

internal sealed class WatchValueConverter : JsonConverter<WatchValue>
{
    public override WatchValue Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetDouble(out double value) && double.IsFinite(value) => new(value),
            JsonTokenType.String => reader.GetString() switch
            {
                "NaN" => new(double.NaN),
                "Infinity" => new(double.PositiveInfinity),
                "-Infinity" => new(double.NegativeInfinity),
                "Visible" => new(Visibility: "Visible"),
                "Collapsed" => new(Visibility: "Collapsed"),
                "Hidden" => new(Visibility: "Hidden"),
                _ => throw new JsonException("Unknown watch value.")
            },
            _ => throw new JsonException("Invalid watch value.")
        };

    public override void Write(Utf8JsonWriter writer, WatchValue value, JsonSerializerOptions options)
    {
        var scalar = value.JsonValue();
        if (scalar is double number) writer.WriteNumberValue(number);
        else writer.WriteStringValue((string)scalar);
    }
}

internal sealed record WatchChange(long Sequence, long ElapsedMs, WatchValue Value);

internal sealed record WatchReply(string Status, string? SubscriptionId = null, string? PropertyName = null,
    WatchValue? Initial = null, long ElapsedMs = 0, long LastSequence = 0, long Missed = 0, WatchChange[]? Changes = null)
{
    internal bool Valid(WatchRequest request, bool winUi = false)
    {
        if (Status is "StaleElement" or "StaleSubscription" or "WatchActive" or "InvalidSequence" or "WatchUnavailable")
            return this == new WatchReply(Status) && Status switch
            {
                "WatchActive" => request.Action == "start",
                "StaleSubscription" or "InvalidSequence" => request.Action != "start",
                _ => true
            };
        if (Changes == null || Changes.Length > WatchHistory.Capacity ||
            PropertyName != request.PropertyName || !ModelPages.Key(SubscriptionId) ||
            Initial is not { } value || !request.Accepts(value, winUi) ||
            request.IsVisibility && value.Visibility != "Visible" ||
            ElapsedMs is < 0 or >= WatchHistory.Lifetime || LastSequence < request.AfterSequence ||
            Missed != Math.Max(0, LastSequence - request.AfterSequence - WatchHistory.Capacity) ||
            Changes.Length != LastSequence - request.AfterSequence - Missed) return false;
        if (request.Action == "start")
            return Status == "started" && LastSequence == 0;
        if (Status != (request.Action == "read" ? "active" : "stopped") ||
            SubscriptionId != request.SubscriptionId) return false;
        long previous = 0, sequence = request.AfterSequence + Missed;
        WatchValue? priorValue = sequence == 0 ? value : null;
        foreach (var entry in Changes)
        {
            if (entry == null || entry.Sequence != ++sequence || entry.ElapsedMs < previous ||
                entry.ElapsedMs > ElapsedMs || !request.Accepts(entry.Value, winUi) ||
                request.IsBoolean && entry.Value.Number != WatchRequest.FlagAt(value.Number!.Value, sequence) ||
                request.IsVisibility && entry.Value == priorValue) return false;
            previous = entry.ElapsedMs;
            priorValue = entry.Value;
        }
        return true;
    }
}

// Owned by one UI thread. Reading does not consume a page.
internal sealed class WatchHistory(WatchRequest start, WatchValue initial)
{
    internal const int Lifetime = 60_000;
    internal const int Capacity = 64;
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly long origin = Environment.TickCount64;
    private readonly Queue<WatchChange> changes = new(Capacity);
    private readonly WatchValue initialValue = initial;
    private WatchValue previous = initial;
    private long last;
    private long Elapsed => Environment.TickCount64 - origin;
    internal bool Expired => Elapsed >= Lifetime;

    internal WatchReply Started() => new("started", id, start.PropertyName, initialValue, Changes: []);

    internal bool Record(object? effective)
    {
        long elapsed = Elapsed;
        if (elapsed >= Lifetime || !start.TryRead(effective, out var value)) return false;
        if ((start.IsBoolean || start.IsVisibility) && value == previous) return true;
        if (changes.Count == Capacity) changes.Dequeue();
        changes.Enqueue(new(++last, elapsed, value));
        previous = value;
        return true;
    }

    internal WatchReply Read(WatchRequest request)
    {
        long elapsed = Elapsed;
        if (elapsed >= Lifetime || id != request.SubscriptionId || start.PropertyName != request.PropertyName)
            return new("StaleSubscription");
        if (request.AfterSequence > last) return new("InvalidSequence");
        long missed = Math.Max(0, last - changes.Count - request.AfterSequence);
        return new(request.Action == "read" ? "active" : "stopped", id, start.PropertyName,
            initialValue, elapsed, last, missed, changes.Where(x => x.Sequence > request.AfterSequence).ToArray());
    }
}
