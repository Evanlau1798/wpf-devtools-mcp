using System.Runtime.CompilerServices;

namespace WpfDevTools.Inspector;

// Called on the owning UI thread. Neither keys nor evidence may keep an application object alive.
internal sealed class RetentionCohort(Func<int>? collections = null)
{
    private sealed class Entry(object source, object binding, object expression, bool explicitSource)
    {
        internal readonly WeakReference<object> Source = new(source);
        internal readonly WeakReference<object> Definition = new(binding);
        internal readonly WeakReference<object> Expression = new(expression);
        internal bool Explicit = explicitSource;
        internal int EndCycle;
    }

    private readonly ConditionalWeakTable<object, Entry> lookup = new();
    private readonly List<Entry> entries = [];
    private readonly long start = Environment.TickCount64;
    private Entry? current;
    private int samples, skipped;
    private int Cycle => collections?.Invoke() ?? GC.CollectionCount(GC.MaxGeneration);
    private long Elapsed => Environment.TickCount64 - start;
    internal bool Expired => Elapsed >= RetentionRequest.Lifetime;

    internal void Sample(object source, object definition, object expression, bool explicitSource)
    {
        if (!lookup.TryGetValue(source, out var entry))
        {
            if (entries.Count == RetentionRequest.Capacity)
            {
                Skip();
                return;
            }
            entry = new(source, definition, expression, explicitSource);
            lookup.Add(source, entry);
            entries.Add(entry);
        }
        else
        {
            // Reappearing sources replace their evidence rather than counting as additional rows.
            entry.Definition.SetTarget(definition);
            entry.Expression.SetTarget(expression);
            entry.Explicit = explicitSource;
        }
        samples++;
        if (current == entry) return;
        EndCurrent();
        current = entry;
    }

    internal void Empty()
    {
        samples++;
        EndCurrent();
    }

    internal void Skip()
    {
        skipped++;
        Empty();
    }

    private void EndCurrent()
    {
        if (current != null) current.EndCycle = Cycle;
        current = null;
    }

    internal RetentionEvidence Report(int threshold)
    {
        int collected = 0, pending = 0, surviving = 0, expressions = 0;
        List<int> associated = [];
        int cycle = Cycle;
        for (int i = 0; i < entries.Count; i++)
        {
            var item = entries[i];
            if (item == current) continue;
            if (cycle == item.EndCycle) pending++;
            else if (!item.Source.TryGetTarget(out _)) collected++;
            else
            {
                surviving++;
                if (item.Expression.TryGetTarget(out _)) expressions++;
                if (item.Explicit && item.Definition.TryGetTarget(out _)) associated.Add(i + 1);
            }
        }
        int ended = collected + pending + surviving;
        var result = RetentionEvidence.Classify(ended, pending, skipped, associated.Count, threshold);
        return new(samples, entries.Count, ended, collected, pending, surviving, associated.Count,
            expressions, skipped, Elapsed, result, result == "potential" ? associated.ToArray() : []);
    }
}
