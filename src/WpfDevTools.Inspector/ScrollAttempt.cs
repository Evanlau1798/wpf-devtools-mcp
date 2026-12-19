using System.Diagnostics;
using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

// Target bounds and viewport dimensions are in DIPs. Logical WPF offsets can be in content units.
internal sealed record ScrollPosition(double HorizontalOffset, double VerticalOffset,
    double ViewportWidth, double ViewportHeight, LayoutBox Bounds, string OffsetUnit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScrollPosition? Outer = null)
{
    internal bool Valid() => Bounds != null && OffsetUnit is "dip" or "content" &&
        double.IsFinite(HorizontalOffset) && HorizontalOffset >= 0 &&
        double.IsFinite(VerticalOffset) && VerticalOffset >= 0 &&
        double.IsFinite(ViewportWidth) && ViewportWidth > 0 &&
        double.IsFinite(ViewportHeight) && ViewportHeight > 0 &&
        double.IsFinite(Bounds.X) && double.IsFinite(Bounds.Y) &&
        double.IsFinite(Bounds.Width) && Bounds.Width > 0 &&
        double.IsFinite(Bounds.Height) && Bounds.Height > 0 &&
        (Outer == null || Outer.Outer == null && Outer.Valid());

    internal bool Fits() => Bounds.Width <= ViewportWidth + .05 && Bounds.Height <= ViewportHeight + .05 &&
        (Outer == null || Outer.Fits());

    private bool InsideLayer() => Bounds.X >= -.05 && Bounds.Y >= -.05 &&
        Bounds.X + Bounds.Width <= ViewportWidth + .05 && Bounds.Y + Bounds.Height <= ViewportHeight + .05;

    internal bool Inside() => InsideLayer() && (Outer == null || Outer.InsideLayer());

    internal bool MovedFrom(ScrollPosition previous)
    {
        if (OffsetUnit != previous.OffsetUnit || Outer?.OffsetUnit != previous.Outer?.OffsetUnit) return false;
        if (HorizontalOffset != previous.HorizontalOffset || VerticalOffset != previous.VerticalOffset) return true;
        // An outer movement alone cannot account for a previously clipped inner target.
        return Outer != null && previous.InsideLayer() && Outer.MovedFrom(previous.Outer!);
    }
}

internal sealed record ScrollReport(string Status, ScrollPosition? Before = null, ScrollPosition? After = null)
{
    internal bool Valid(bool nested = false) => Status switch
    {
        "StaleElement" or "ScrollUnavailable" or "ScrollInterrupted" or "ScrollNotConfirmed" =>
            Before == null && After == null,
        "AlreadyVisible" => Before != null && (Before.Outer != null) == nested && Before.Valid() && Before.Inside() && After == Before,
        "Scrolled" => Before != null && (Before.Outer != null) == nested && Before.Valid() && Before.Fits() &&
            !Before.Inside() && After != null &&
            After.Valid() && After.Inside() && After.MovedFrom(Before),
        _ => false
    };
}

// Keep framework access on the UI queue, including cleanup after cancellation.
internal abstract class ScrollAttempt
{
    protected abstract bool Enqueue(Action action);
    protected abstract string? Select();
    protected abstract bool Current();
    protected abstract ScrollPosition? Position();
    protected abstract void Request();
    protected abstract void Release();

    internal async Task<ScrollReport> Run(CancellationToken token)
    {
        ScrollPosition? before = null, previous = null;
        bool sent = false, released = false;
        const int intervalMs = 40, maxTurns = 16;
        long started = 0;
        try
        {
            for (int i = 0; ; i++)
            {
                if (i > 0) await Task.Delay(intervalMs, token).ConfigureAwait(false);
                var completion = new TaskCompletionSource<ScrollReport?>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!Enqueue(() => Visit(i == maxTurns, completion)))
                    return new(sent ? "ScrollInterrupted" : "StaleElement");
                var decision = await completion.Task.WaitAsync(token).ConfigureAwait(false);
                if (decision != null) return decision;
            }
        }
        finally
        {
            // Cancellation can win even while the target is still running its handlers.
            if (!released) Enqueue(Detach);
        }

        void Detach()
        {
            if (released) return;
            released = true;
            Release();
        }

        void Visit(bool last, TaskCompletionSource<ScrollReport?> completion)
        {
            try
            {
                bool first = !sent;
                var result = Observe();
                // Include dispatcher backlog and identity checks in the observation window.
                // A delayed turn still gets to confirm movement or detect a stale target.
                bool elapsed = !first && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= intervalMs * maxTurns;
                if (result == null && (last || elapsed))
                    result = new("ScrollNotConfirmed");
                if (result != null) Detach();
                completion.TrySetResult(result);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Detach();
                completion.TrySetCanceled(token);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
            {
                Detach();
                completion.TrySetResult(new(sent ? "ScrollInterrupted" : "ScrollUnavailable"));
            }
        }

        ScrollReport? Observe()
        {
            token.ThrowIfCancellationRequested();
            if (!sent && Select() is { } failure) return new(failure);
            if (!Current()) return new(sent ? "ScrollInterrupted" : "StaleElement");
            var value = Position();
            if (!Current()) return new(sent ? "ScrollInterrupted" : "StaleElement");
            if (!sent)
            {
                if (value?.Valid() != true || !value.Fits()) return new("ScrollUnavailable");
                if (value.Inside()) return new("AlreadyVisible", value, value);
                token.ThrowIfCancellationRequested();
                before = value;
                sent = true;
                Request();
                started = Stopwatch.GetTimestamp();
                if (!Current()) return new("ScrollInterrupted");
            }
            else if (value != null && value == previous && value.Valid() && value.Inside() && value.MovedFrom(before!))
                return new("Scrolled", before, value);
            previous = value;
            return null;
        }
    }
}
