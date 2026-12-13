using System.Diagnostics;

namespace WpfDevTools.Inspector;

internal sealed record FrameDistribution(int Count, double Median, double P95, double Maximum)
{
    internal static FrameDistribution? Of(double[] values)
    {
        if (values.Length == 0) return null;
        Array.Sort(values);
        int n = values.Length;
        return new(n, (values[(n - 1) / 2] + values[n / 2]) / 2,
            values[(95 * n - 1) / 100], values[^1]);
    }

    internal static bool Valid(FrameDistribution? data, int count, double limit) =>
        count == 0 ? data == null : data != null && data.Count == count &&
        0 <= data.Median && data.Median <= data.P95 && data.P95 <= data.Maximum && data.Maximum <= limit;
}

internal sealed record FrameReport(double SampleMs, int Callbacks, int Dropped, FrameDistribution? IntervalMs,
    FrameDistribution? FrameDurationMs, int? VisualCount = null, string? CountError = null)
{
    internal bool Valid(bool sdk)
    {
        if (SampleMs is < 990 or > 5000 || !double.IsFinite(SampleMs) || Callbacks < 0 ||
            Dropped != Math.Max(0, Callbacks - FrameLog.Limit)) return false;
        int retained = Callbacks - Dropped;
        return FrameDistribution.Valid(IntervalMs, Math.Max(0, retained - 1), SampleMs + .001) &&
            FrameDistribution.Valid(FrameDurationMs, sdk ? retained : 0, TimeSpan.MaxValue.TotalMilliseconds) &&
            (VisualCount == null ? CountError is "TreeLimit" or "TreeUnavailable"
                : VisualCount is > 0 and <= 12_000 && CountError == null);
    }
}

// Bound the callback's work. Copy and sort the retained sample only after detaching.
internal sealed class FrameLog
{
    internal const int Limit = 512;
    internal const int DurationMs = 1000;
    private readonly (double Time, double Duration)[] buffer = new (double, double)[Limit];
    private readonly long start = Stopwatch.GetTimestamp();
    private int count;
    private bool closed;

    internal void Add(double frameDuration = 0)
    {
        lock (buffer)
        {
            if (closed) return;
            buffer[count++ % Limit] = (Stopwatch.GetElapsedTime(start).TotalMilliseconds, frameDuration);
        }
    }

    internal FrameReport Finish(bool sdk)
    {
        lock (buffer)
        {
            closed = true;
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            int kept = Math.Min(Limit, count);
            int dropped = count - kept;
            var intervals = new double[Math.Max(0, kept - 1)];
            var durations = sdk ? new double[kept] : [];
            double previous = 0;
            for (int i = 0; i < kept; i++)
            {
                var item = buffer[(i + dropped) % Limit];
                if (i > 0) intervals[i - 1] = item.Time - previous;
                if (sdk) durations[i] = item.Duration;
                previous = item.Time;
            }
            return new(elapsed, count, dropped, FrameDistribution.Of(intervals), FrameDistribution.Of(durations));
        }
    }
}
