namespace WpfDevTools.Inspector;

internal sealed class RetentionObservation(RetentionRequest request)
{
    private readonly string id = Guid.NewGuid().ToString("N");
    internal string PropertyName => request.PropertyName;
    internal RetentionCohort Log { get; } = new();

    internal bool Matches(RetentionRequest query) =>
        query.ObservationId == id && query.PropertyName == PropertyName && query.Threshold == request.Threshold;

    internal RetentionReply Reply(string action)
    {
        var evidence = Log.Report(request.Threshold);
        if (evidence.ElapsedMs >= RetentionRequest.Lifetime)
            return new(action == "start" ? "StaleElement" : "StaleObservation");
        var state = action switch { "start" => "started", "read" => "active", _ => "stopped" };
        return new(state, id, PropertyName, request.Threshold, evidence);
    }
}
