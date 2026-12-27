using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record RouteRequest(string EventName, string? OwnerType, string Action,
    string? SubscriptionId, long AfterSequence)
{
    internal static bool Label(string? value) => value is { Length: > 0 and <= 180 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    internal bool Valid() => Label(EventName) && (OwnerType == null || Label(OwnerType)) &&
        (Action == "start" ? SubscriptionId == null && AfterSequence == 0 :
            Action is "read" or "stop" && ModelPages.Key(SubscriptionId) && AfterSequence >= 0);

    internal bool SupportedBySdk() => OwnerType == null && KnownEvent(EventName);

    internal static bool FocusEvent(string? eventName) => eventName is "GettingFocus" or "LosingFocus";

    internal static bool KnownEvent(string? eventName) => FocusEvent(eventName) || eventName is
        "BringIntoViewRequested" or "Tapped" or "PreviewKeyDown" or "KeyDown" or "PreviewKeyUp" or "KeyUp";
}

internal sealed record RouteVisit(long Sequence, long ElapsedMs, int Distance, bool Handled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Cancel = null);

internal sealed record RouteReply(string Status, string? SubscriptionId = null, string? EventName = null,
    string? OwnerType = null, string? Strategy = null, long ElapsedMs = 0,
    long LastSequence = 0, long Missed = 0, RouteVisit[]? Visits = null)
{
    internal bool Valid(RouteRequest request, bool sdk)
    {
        if (Visits == null)
            return this == new RouteReply(Status) && Status switch
            {
                "TraceActive" or "UnknownEvent" or "AmbiguousEvent" or "TraceUnavailable" => request.Action == "start",
                "StaleElement" => true,
                "StaleSubscription" or "InvalidSequence" => request.Action != "start",
                _ => false
            };
        if (Visits.Length > RouteLog.Capacity || SubscriptionId == null || !ModelPages.Key(SubscriptionId) ||
            !RouteRequest.Label(OwnerType) || EventName != request.EventName ||
            request.OwnerType != null && request.OwnerType != OwnerType ||
            Strategy is not ("Direct" or "Bubble" or "Tunnel") ||
            ElapsedMs is < 0 or >= RouteLog.Lifetime || LastSequence < request.AfterSequence ||
            Missed != Math.Max(0, LastSequence - request.AfterSequence - RouteLog.Capacity) ||
            Visits.Length != LastSequence - request.AfterSequence - Missed) return false;
        if (sdk && (!request.SupportedBySdk() || OwnerType != "Microsoft.UI.Xaml.UIElement" ||
            Strategy != (EventName.StartsWith("Preview", StringComparison.Ordinal) ? "Tunnel" : "Bubble"))) return false;
        if (request.Action == "start") return Status == "started" && LastSequence == 0;
        if (Status != (request.Action == "read" ? "active" : "stopped") ||
            SubscriptionId != request.SubscriptionId) return false;
        long previous = 0, sequence = request.AfterSequence + Missed;
        foreach (var visit in Visits)
        {
            if (visit == null || visit.Cancel.HasValue != (sdk && RouteRequest.FocusEvent(EventName)) ||
                visit.Sequence != ++sequence || visit.ElapsedMs < previous ||
                visit.ElapsedMs > ElapsedMs || visit.Distance is < 0 or > 127 ||
                Strategy == "Direct" && visit.Distance != 0) return false;
            previous = visit.ElapsedMs;
        }
        return true;
    }
}

internal sealed class RouteLog(RouteRequest start, string ownerType, string strategy)
{
    internal const int Lifetime = 60_000;
    internal const int Capacity = 64;
    private readonly long origin = Environment.TickCount64;
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly Queue<RouteVisit> visits = new(Capacity);
    private long last;
    private long Elapsed => Environment.TickCount64 - origin;
    internal bool Expired => Elapsed >= Lifetime;

    internal RouteReply Started() => new("started", id, start.EventName, ownerType, strategy, Visits: []);

    internal void Record(int distance, bool handled, bool? cancel = null)
    {
        long elapsed = Elapsed;
        if (elapsed >= Lifetime) return;
        if (visits.Count == Capacity) visits.Dequeue();
        visits.Enqueue(new(++last, elapsed, distance, handled, cancel));
    }

    internal RouteReply Read(RouteRequest request)
    {
        var elapsed = Elapsed;
        if (elapsed >= Lifetime || request.EventName != start.EventName || request.OwnerType != start.OwnerType ||
            request.SubscriptionId != id) return new("StaleSubscription");
        if (request.AfterSequence > last) return new("InvalidSequence");
        long missed = Math.Max(0, last - request.AfterSequence - visits.Count);
        return new(request.Action == "read" ? "active" : "stopped", id, start.EventName, ownerType, strategy,
            elapsed, last, missed, visits.Where(v => v.Sequence > request.AfterSequence).ToArray());
    }
}
