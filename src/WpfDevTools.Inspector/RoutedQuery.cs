namespace WpfDevTools.Inspector;

internal sealed record RoutedQuery(string EventName, string? OwnerType, string? DispatchId)
{
    internal bool Valid(string method) => Label(EventName) && (OwnerType == null || Label(OwnerType)) &&
        (method == "eventHandlers" ? DispatchId == null : method == "raiseEvent" && ModelPages.Key(DispatchId));

    internal static bool Label(string? name) => RouteRequest.Label(name);
}

internal sealed record RoutedRegistration(string Source, string? RegisteredOn, string DeclaringType,
    string Method, bool HandledEventsToo, int Registration, int Invocation);

internal sealed record RoutedReport(string Status, string? EventName = null, string? OwnerType = null,
    string? Strategy = null, RoutedRegistration[]? Handlers = null, string[]? Unavailable = null,
    string? DispatchId = null, bool? Handled = null)
{
    internal const int Limit = 48;
    internal static readonly string[] Layers = ["class", "instance", "style", "template", "parentTemplate"];

    internal bool Valid(RoutedQuery query)
    {
        if (Status != "Observed")
        {
            if (Status == "Raised") return query.DispatchId != null && Handled != null &&
                this == new RoutedReport(Status, Handled: Handled);
            if (this != new RoutedReport(Status)) return false;
            return query.DispatchId == null
                ? Status is "StaleElement" or "UnknownEvent" or "AmbiguousEvent" or "EventsUnavailable" or "HandlerLimit"
                : Status is "StaleDispatch" or "DispatchInterrupted";
        }
        if (query.DispatchId != null || EventName != query.EventName || !RoutedQuery.Label(OwnerType) ||
            query.OwnerType != null && query.OwnerType != OwnerType || Handled != null ||
            Strategy is not ("Tunnel" or "Bubble" or "Direct") ||
            Handlers is not { Length: <= Limit } || Unavailable is not { Length: <= 5 } ||
            Unavailable.Distinct().Count() != Unavailable.Length || Unavailable.Any(v => !Layers.Contains(v)) ||
            DispatchId != null && (!ModelPages.Key(DispatchId) || Unavailable.Length != 0)) return false;
        RoutedRegistration? previous = null;
        int layer = -1;
        foreach (var entry in Handlers)
        {
            if (entry == null || !RoutedQuery.Label(entry.Method) || !RoutedQuery.Label(entry.DeclaringType) ||
                (entry.Source == "class" ? !RoutedQuery.Label(entry.RegisteredOn) : entry.RegisteredOn != null) ||
                !Layers.Contains(entry.Source) || Unavailable.Contains(entry.Source)) return false;
            int index = Array.IndexOf(Layers, entry.Source);
            if (index < layer) return false;
            layer = index;
            if (entry.Registration == previous?.Registration)
            {
                if (entry.Source != previous.Source || entry.RegisteredOn != previous.RegisteredOn ||
                    entry.HandledEventsToo != previous.HandledEventsToo || entry.Invocation != previous.Invocation + 1)
                    return false;
            }
            else if (entry.Registration != (previous?.Registration ?? 0) + 1 || entry.Invocation != 1) return false;
            previous = entry;
        }
        return true;
    }
}
