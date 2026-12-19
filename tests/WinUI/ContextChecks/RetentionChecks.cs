using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

public sealed class RetentionRow
{
    internal int Reads;
    public double Value { get { Reads++; return 132; } }
}

internal static class RetentionChecks
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Replace(Border field, RetentionRow row, List<Binding>? keep = null)
    {
        var binding = new Binding { Source = row, Path = new PropertyPath("Value"), Mode = BindingMode.OneWay };
        field.SetBinding(FrameworkElement.WidthProperty, binding);
        keep?.Add(binding);
    }

    internal static async Task Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            await Task.Delay(80);
            await Task.Run(() =>
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
                GC.WaitForPendingFinalizers();
            });
        }
    }

    internal static async Task Verify(StackPanel parent, Client client, bool prior)
    {
        if (!prior) await RecycledBindingChecks.Verify(parent, client);
        var field = new Border { Name = "RetentionField", Height = 6 };
        parent.Children.Insert(0, field);
        try
        {
            List<Binding> keep = [];
            var bound = new RetentionRow();
            var cached = new RetentionRow();
            Replace(field, bound, keep);
            await Task.Delay(130);
            string id = await client.Select("sdkName", field.Name);
            int baseline = bound.Reads;
            if (prior) await client.RejectRowObservation(id);
            var started = await client.Retention(id);
            string key = started.GetProperty("observationId").GetString()!;
            if (bound.Reads != baseline || started.GetProperty("source").GetString() != "sdk")
                throw new InvalidOperationException("Unexpected source evaluation.");
            await client.Retention(id, error: "ObservationActive");
            var frames = client.RenderStats();
            await Task.Delay(180);
            Replace(field, cached);
            int reads = cached.Reads;
            await Task.Delay(250);
            if (frames.IsCompleted) throw new InvalidOperationException("Rendering sample ended before rebinding.");
            Replace(field, new());
            if ((await frames).GetProperty("eventName").GetString() != "Rendered" ||
                cached.Reads != reads || bound.Reads != baseline)
                throw new InvalidOperationException("Rendering and retention interfered with binding reads.");
            await client.Retention(id, "read", key);
            await Collect();
            var live = (await client.Retention(id, "read", key)).GetProperty("evidence");
            if (live.GetProperty("distinct").GetInt32() != 3 || live.GetProperty("surviving").GetInt32() != 2 ||
                live.GetProperty("associated").GetInt32() != 1 || live.GetProperty("finding").GetString() != "potential" ||
                live.GetProperty("candidates")[0].GetInt32() != 1)
                throw new InvalidOperationException($"Unexpected cohort {live}.");
            keep.Clear();
            await Collect();
            var stopped = (await client.Retention(id, "stop", key)).GetProperty("evidence");
            if (stopped.GetProperty("finding").GetString() != "belowThreshold" ||
                stopped.GetProperty("candidates").GetArrayLength() != 0)
                throw new InvalidOperationException($"Stale retention finding {stopped}.");
            GC.KeepAlive(cached);
            GC.KeepAlive(bound);
            await client.Retention(id, "read", key, "StaleObservation");
            var again = await client.Retention(id);
            string previous = again.GetProperty("observationId").GetString()!;
            string next = await client.Select("sdkName", field.Name);
            await client.Retention(next, "read", previous, "StaleObservation");
            await client.Retention(id, "read", previous, "StaleElement");

            // Grow an unrelated branch past the name-search limit after selection.
            var siblings = new Canvas { Height = 1 };
            for (int i = 0; i < 12_010; i++) siblings.Children.Add(new Border());
            parent.Children.Add(siblings);
            try
            {
                var page = await client.Tree(next);
                if (page.GetProperty("visited").GetInt32() != 1)
                    throw new InvalidOperationException("Content traversal escaped the selected Border.");
                var session = await client.Retention(next);
                var active = session.GetProperty("observationId").GetString()!;
                await client.Retention(next, "read", active);
                await client.Retention(next, "stop", active);
                var last = await client.Retention(next);
                field.DataContext = new object();
                await client.Retention(next, "read", last.GetProperty("observationId").GetString()!, "StaleElement");
            }
            finally { parent.Children.Remove(siblings); }
        }
        finally { parent.Children.Remove(field); }
    }
}
