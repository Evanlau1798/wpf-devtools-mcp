using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ContextChecks;

// The same managed projection switches data. This is not authorization for generated rows.
internal static class RecycledBindingChecks
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Show(Border field, RetentionRow row, List<Binding>? retained = null)
    {
        field.ClearValue(FrameworkElement.WidthProperty);
        field.DataContext = row;
        var binding = new Binding { Source = row, Path = new PropertyPath("Value"), Mode = BindingMode.OneWay };
        field.SetBinding(FrameworkElement.WidthProperty, binding);
        retained?.Add(binding);
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var field = new Border { Name = "ChangingRow", Height = 6 };
        var sibling = new Border { Name = "DifferentRow", Height = 6 };
        parent.Children.Insert(0, field);
        parent.Children.Insert(1, sibling);
        try
        {
            var anchor = new RetentionRow();
            var cached = new RetentionRow();
            var current = new RetentionRow();
            List<Binding> keep = [];
            Show(field, anchor, keep);
            Show(sibling, new());
            await Task.Delay(140);
            var id = await client.Select("sdkName", field.Name);
            int before = anchor.Reads;
            if (before == 0 || field.ActualWidth != 132) throw new InvalidOperationException("No live binding.");
            var start = await client.RowSamples(id);
            if (start.GetProperty("sampling").GetString() != "explicitRows" ||
                start.GetProperty("source").GetString() != "sdk" || start.GetProperty("provesLeak").GetBoolean() ||
                start.TryGetProperty("samplePeriodMs", out _) || anchor.Reads != before)
                throw new InvalidOperationException("Unexpected row mode.");
            var key = start.GetProperty("observationId").GetString();
            await client.Retention(id, error: "ObservationActive");
            await client.RowSamples(id, error: "ObservationActive");
            Show(field, new());
            await Task.Delay(160);
            await client.RowSamples(id, "read", key, "StaleElement");
            Show(field, cached);
            await Task.Delay(100);
            id = await client.Select("sdkName", field.Name);
            int baseline = cached.Reads;
            var second = (await client.RowSamples(id, "read", key)).GetProperty("evidence");
            if (second.GetProperty("samples").GetInt32() != 2 || second.GetProperty("distinct").GetInt32() != 2 ||
                cached.Reads != baseline || baseline == 0) throw new InvalidOperationException("Sampled unselected data.");
            Show(field, current);
            await Task.Delay(120);
            id = await client.Select("sdkName", field.Name);
            int last = current.Reads;
            await client.RowSamples(id, "read", key);
            await RetentionChecks.Collect();
            var held = (await client.RowSamples(id, "read", key)).GetProperty("evidence");
            if (held.GetProperty("samples").GetInt32() != 4 || held.GetProperty("distinct").GetInt32() != 3 ||
                held.GetProperty("ended").GetInt32() != 2 || held.GetProperty("surviving").GetInt32() != 2 ||
                held.GetProperty("associated").GetInt32() != 1 || held.GetProperty("finding").GetString() != "potential" ||
                held.GetProperty("candidates")[0].GetInt32() != 1)
                throw new InvalidOperationException($"Mismatched SDK row evidence: {held}");
            keep.Clear();
            await RetentionChecks.Collect();
            var stopped = (await client.RowSamples(id, "stop", key)).GetProperty("evidence");
            if (stopped.GetProperty("associated").GetInt32() != 0 ||
                stopped.GetProperty("finding").GetString() != "belowThreshold" ||
                stopped.GetProperty("candidates").GetArrayLength() != 0 ||
                current.Reads != last || last == 0 || cached.Reads != baseline || anchor.Reads != before)
                throw new InvalidOperationException($"Stale SDK row candidates: {stopped}");
            await client.RowSamples(id, "read", key, "StaleObservation");
            var timer = await client.Retention(id);
            await client.RowSamples(id, error: "ObservationActive");
            await client.Retention(id, "stop", timer.GetProperty("observationId").GetString());
            // Reselecting the same visual can sample a new row. Selecting a peer ends that permission.
            var pending = (await client.RowSamples(id)).GetProperty("observationId").GetString();
            var wrong = await client.Select("sdkName", sibling.Name);
            await client.RowSamples(wrong, "read", pending, "StaleObservation");
            id = await client.Select("sdkName", field.Name);
            await client.RowSamples(id, "read", pending, "StaleObservation");

            var renamed = (await client.RowSamples(id)).GetProperty("observationId").GetString();
            field.Name = "Switched";
            field.Name = "ChangingRow";
            id = await client.Select("sdkName", field.Name);
            await client.RowSamples(id, "read", renamed, "StaleObservation");

            var changing = (await client.RowSamples(id)).GetProperty("observationId").GetString();
            Show(field, new());
            await Task.Delay(100);
            await client.RowSamples(id, "read", changing, "StaleElement");
            await client.RejectList("MissingControl", "FieldNotFound");
            id = await client.Select("sdkName", field.Name);
            await client.RowSamples(id, "read", changing, "StaleObservation");
            Console.WriteLine("WinUI: changing the selection revoked the old row observation, including after data invalidation.");
            Console.WriteLine("WinUI: explicitly sampled three sources, skipped a fourth, withdrew the paired candidate.");
            GC.KeepAlive(anchor);
            GC.KeepAlive(cached);
        }
        finally
        {
            parent.Children.Remove(field);
            parent.Children.Remove(sibling);
        }
    }
}
