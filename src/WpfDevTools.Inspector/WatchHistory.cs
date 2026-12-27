using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record WatchRequest(string PropertyName, string Action, string? SubscriptionId, long AfterSequence,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BindingPartId = null)
{
    internal bool IsBoolean => PropertyName is "IsEnabled" or "IsHitTestVisible";

    // Keep the bounded pipe history numeric. Project flags as JSON booleans at the MCP boundary.
    internal bool TryRead(object? effective, out double value)
    {
        if (IsBoolean && effective is bool flag)
        {
            value = flag ? 1 : 0;
            return true;
        }
        value = effective is double number ? number : default;
        return !IsBoolean && effective is double && Accepts(value);
    }

    internal bool Valid() => BindingPartId == null && (IsBoolean || PropertyName is "Width" or "Height" or "MinWidth" or "MinHeight" or
        "MaxWidth" or "MaxHeight" or "Opacity") && ValidCursor();

    internal bool ValidCursor() => Action == "start"
        ? SubscriptionId == null && AfterSequence == 0
        : Action is "read" or "stop" && ModelPages.Key(SubscriptionId) && AfterSequence >= 0;

    // Boolean callbacks can repeat. A transition always flips the previous effective state.
    internal static double FlagAt(double initial, long sequence) => sequence % 2 == 0 ? initial : 1 - initial;

    internal bool Accepts(double value) => PropertyName switch
    {
        "Width" or "Height" => double.IsNaN(value) || double.IsFinite(value) && value >= 0,
        "MaxWidth" or "MaxHeight" => value >= 0,
        "MinWidth" or "MinHeight" => double.IsFinite(value) && value >= 0,
        "Opacity" => double.IsFinite(value),
        _ => IsBoolean && value is 0 or 1
    };
}

internal sealed record WatchChange(long Sequence, long ElapsedMs,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double Value);

internal sealed record WatchReply(string Status, string? SubscriptionId = null, string? PropertyName = null,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double? Initial = null,
    long ElapsedMs = 0, long LastSequence = 0, long Missed = 0, WatchChange[]? Changes = null)
{
    internal bool Valid(WatchRequest request)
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
            Initial is not { } value || !request.Accepts(value) ||
            ElapsedMs is < 0 or >= WatchHistory.Lifetime || LastSequence < request.AfterSequence ||
            Missed != Math.Max(0, LastSequence - request.AfterSequence - WatchHistory.Capacity) ||
            Changes.Length != LastSequence - request.AfterSequence - Missed) return false;
        if (request.Action == "start")
            return Status == "started" && LastSequence == 0;
        if (Status != (request.Action == "read" ? "active" : "stopped") ||
            SubscriptionId != request.SubscriptionId) return false;
        long previous = 0, sequence = request.AfterSequence + Missed;
        foreach (var entry in Changes)
        {
            if (entry == null || entry.Sequence != ++sequence || entry.ElapsedMs < previous ||
                entry.ElapsedMs > ElapsedMs || !request.Accepts(entry.Value) ||
                request.IsBoolean && entry.Value != WatchRequest.FlagAt(value, sequence)) return false;
            previous = entry.ElapsedMs;
        }
        return true;
    }
}

// Owned by one UI thread. The callback records fixed-size effective values only.
// Reading does not consume a page. A cursor can be retried until the ring moves.
internal sealed class WatchHistory(WatchRequest start, double initial)
{
    internal const int Lifetime = 60_000;
    internal const int Capacity = 64;
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly long origin = Environment.TickCount64;
    private readonly Queue<WatchChange> changes = new(Capacity);
    private long last;
    private long Elapsed => Environment.TickCount64 - origin;
    internal bool Expired => Elapsed >= Lifetime;

    internal WatchReply Started() => new("started", id, start.PropertyName, initial, Changes: []);

    internal bool Record(object? effective)
    {
        long elapsed = Elapsed;
        if (elapsed >= Lifetime || !start.TryRead(effective, out double value)) return false;
        if (start.IsBoolean && value == WatchRequest.FlagAt(initial, last)) return true;
        if (changes.Count == Capacity) changes.Dequeue();
        changes.Enqueue(new(++last, elapsed, value));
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
            initial, elapsed, last, missed, changes.Where(x => x.Sequence > request.AfterSequence).ToArray());
    }
}
