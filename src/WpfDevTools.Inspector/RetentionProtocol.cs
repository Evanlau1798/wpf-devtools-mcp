namespace WpfDevTools.Inspector;

internal sealed record RetentionRequest(string Action, string PropertyName, int Threshold, string? ObservationId)
{
    internal const int Capacity = 512;
    internal const int Lifetime = 60000;
    internal const int Period = 50;

    internal bool Valid() => PropertyName is ("Width" or "Height" or "Opacity") &&
        Threshold is >= 1 and <= Capacity && (Action == "start"
            ? ObservationId == null
            : Action is "read" or "stop" && ModelPages.Key(ObservationId));
}

internal sealed record RetentionReply(string Status, string? ObservationId = null, string? PropertyName = null,
    int Threshold = 0, RetentionEvidence? Evidence = null)
{
    internal bool Valid(RetentionRequest request)
    {
        if (Evidence == null)
            return this == new RetentionReply(Status) && Status switch
            {
                "ObservationActive" or "RetentionUnavailable" => request.Action == "start",
                "StaleObservation" => request.Action != "start",
                "StaleElement" => true,
                _ => false
            };
        if (Threshold != request.Threshold || PropertyName != request.PropertyName ||
            !ModelPages.Key(ObservationId) || !Evidence.Valid(Threshold)) return false;
        if (request.Action == "start")
            return Status == "started" && Evidence is { Samples: 1, Distinct: 1, Ended: 0, Skipped: 0 };
        return ObservationId == request.ObservationId && Status == (request.Action == "read" ? "active" : "stopped");
    }
}

internal sealed record RetentionEvidence(int Samples, int Distinct, int Ended, int Collected, int Pending,
    int Surviving, int Associated, int Expressions, int Skipped, long ElapsedMs, string Finding, int[] Candidates)
{
    internal static string Classify(int ended, int pending, int skipped, int associated, int threshold) =>
        ended == 0 || pending != 0 || skipped != 0 ? "inconclusive" :
        associated >= threshold ? "potential" : "belowThreshold";

    internal bool Valid(int threshold) =>
        ElapsedMs is >= 0 and < RetentionRequest.Lifetime &&
        Distinct is >= 1 and <= RetentionRequest.Capacity &&
        Ended >= Distinct - 1 && Ended <= Distinct &&
        Collected >= 0 && Pending >= 0 && Surviving >= 0 && (long)Collected + Pending + Surviving == Ended &&
        Associated >= 0 && Associated <= Surviving && Expressions >= 0 && Expressions <= Surviving &&
        Skipped >= 0 && Samples >= (long)Distinct + Skipped &&
        Finding == Classify(Ended, Pending, Skipped, Associated, threshold) &&
        Candidates != null && Candidates.Length == (Finding == "potential" ? Associated : 0) &&
        Candidates.All(n => n >= 1 && n <= Distinct) && Candidates.SequenceEqual(Candidates.Distinct().Order());
}
