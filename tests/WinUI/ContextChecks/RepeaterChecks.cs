using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ContextChecks;

internal static class RepeaterChecks
{
    private sealed record Row(int Key);

    internal static async Task Verify(StackPanel parent, Client client)
    {
        await CheckListShift(parent, client);
        var rows = new ObservableCollection<Row>(Enumerable.Range(0, 1200).Select(i => new Row(i)));
        var panel = new ItemsRepeater
        {
            VerticalCacheLength = 6,
            ItemTemplate = (DataTemplate)Application.Current.Resources["ScrollRow"],
            ItemsSource = rows
        };
        var viewer = new ScrollViewer
        {
            Content = panel, Width = 180, Height = 100,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        parent.Children.Insert(0, viewer);
        try
        {
            for (int n = 0; n < 30 && panel.TryGetElement(5) == null; n++) await Task.Delay(50);
            if (panel.TryGetElement(5) is not Border row || panel.TryGetElement(910) != null ||
                row.Child is not TextBlock { Name: "NestedRowText" } || !ReferenceEquals(row.DataContext, rows[5]))
                throw new InvalidOperationException("Expected the offset row and no distant row.");
            row.Name = "RepeatedRow";
            int changes = 0, cleared = 0, prepared = 0, unloaded = 0, data = 0, requests = 0;
            panel.ElementIndexChanged += (_, e) => { if (ReferenceEquals(e.Element, row)) changes++; };
            panel.ElementClearing += (_, e) => { if (ReferenceEquals(e.Element, row)) cleared++; };
            panel.ElementPrepared += (_, e) => { if (ReferenceEquals(e.Element, row)) prepared++; };
            row.Unloaded += (_, _) => unloaded++;
            row.DataContextChanged += (_, _) => data++;
            row.BringIntoViewRequested += (_, _) => requests++;

            void Shift()
            {
                var context = row.DataContext;
                int before = changes;
                rows.Insert(0, new Row(-1));
                if (panel.GetElementIndex(row) != 6) throw new InvalidOperationException("Index did not advance.");
                rows.RemoveAt(0);
                if (changes - before != 2 || !ReferenceEquals(panel.TryGetElement(5), row) ||
                    !ReferenceEquals(context, row.DataContext) || unloaded + data + cleared + prepared != 0)
                    throw new InvalidOperationException($"Expected an index-only round trip: {changes}, {unloaded}, {data}, {cleared}, {prepared}.");
            }

            Shift();
            Console.WriteLine($"Repeater initial index={panel.GetElementIndex(row)} y={Y()} changes={changes} unload={unloaded} data={data}");
            await client.RequireSkipped("NestedRowText");
            var id = await client.Select("sdkName", row.Name);
            var first = await client.Visual(id, size: 1);
            var second = await client.Visual(cursor: first.GetProperty("nextCursor").GetString());
            if (second.GetProperty("nodes")[0].GetProperty("name").GetString() != "NestedRowText" ||
                second.GetProperty("nodes")[0].TryGetProperty("elementId", out var child) &&
                    child.ValueKind != System.Text.Json.JsonValueKind.Null)
                throw new InvalidOperationException("An SDK row child was missing or became actionable.");
            var pending = await client.Visual(id, size: 1);
            if (panel.TryGetElement(910) != null || Y() < viewer.ViewportHeight || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("Lookup scrolled or realized the distant row.");
            Shift();
            await client.Visual(cursor: pending.GetProperty("nextCursor").GetString(), error: "StaleElement");
            await client.Visual(id, error: "StaleElement");
            await client.Scroll(id, "StaleElement");
            if (requests != 0 || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("The original row was scrolled after an index round trip.");

            var duplicate = (Border)panel.TryGetElement(1);
            duplicate.Name = row.Name;
            await client.Ambiguous(row.Name);
            duplicate.Name = "";
            await client.Read("get_viewmodel", await client.Select("sdkName", row.Name), stale: true);
            await client.Tree(await client.Select("sdkName", row.Name), error: "StaleElement");
            await client.Retention(await client.Select("sdkName", row.Name), error: "StaleElement");
            await client.RowSamples(await client.Select("sdkName", row.Name), error: "StaleElement");
            bool reenter = true;
            row.BringIntoViewRequested += (_, e) =>
            {
                if (!reenter) return;
                reenter = false;
                e.Handled = true;
                Shift();
            };
            var interrupted = await client.Select("sdkName", row.Name);
            await client.Scroll(interrupted, "ScrollInterrupted");
            await client.Scroll(interrupted, "StaleElement");
            if (reenter || requests != 1 || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("An interrupted request was not retired exactly once.");
            requests = 0;
            var fresh = await client.Select("sdkName", row.Name);
            var moved = await client.Scroll(fresh);
            if (fresh == id || moved.GetProperty("status").GetString() != "Scrolled" ||
                moved.GetProperty("source").GetString() != "sdk" || requests != 1 || viewer.VerticalOffset <= 0 ||
                Math.Abs(viewer.VerticalOffset - moved.GetProperty("after").GetProperty("verticalOffset").GetDouble()) > .05 ||
                Y() < -.05 || Y() + row.ActualHeight > viewer.ViewportHeight + .05 ||
                panel.GetElementIndex(row) != 5 || !ReferenceEquals(row.DataContext, rows[5]))
                throw new InvalidOperationException("Unverified offset, viewport or row.");
            if ((await client.Scroll(fresh)).GetProperty("status").GetString() != "AlreadyVisible" || requests != 1)
                throw new InvalidOperationException("Unnecessary second view request.");
            Console.WriteLine($"Repeated row key=5 offset={viewer.VerticalOffset} y={Y()} size={row.ActualHeight}/{viewer.ViewportHeight} requests={requests}");

            var previous = await client.Visual(fresh, size: 1);
            viewer.ChangeView(null, 910 * 32, null, true);
            for (int n = 0; n < 30 && panel.TryGetElement(910) == null; n++) await Task.Delay(50);
            if (panel.TryGetElement(910) == null || cleared == 0 || panel.TryGetElement(5) != null)
                throw new InvalidOperationException("Expected a virtualized row transition.");
            await client.Visual(cursor: previous.GetProperty("nextCursor").GetString(), error: "StaleElement");
            await client.Scroll(fresh, "StaleElement");
            int index = panel.GetElementIndex(row);
            Console.WriteLine($"Recycling index={index} clearing={cleared} prepared={prepared} requests={requests}");
            if (requests != 1) throw new InvalidOperationException("Recycled row was scrolled.");
            if (index < 0 || prepared == 0 || !ReferenceEquals(row.DataContext, rows[index]))
                throw new InvalidOperationException("Did not observe reuse with a new record.");
            var recycled = await client.Select("sdkName", row.Name);
            await client.Visual(recycled);
            var next = await client.Scroll(recycled);
            if (recycled == fresh || panel.GetElementIndex(row) != index || !ReferenceEquals(row.DataContext, rows[index]) ||
                next.GetProperty("status").GetString() is not ("Scrolled" or "AlreadyVisible") ||
                requests > 2 || Y() < -.05 || Y() + row.ActualHeight > viewer.ViewportHeight + .05)
                throw new InvalidOperationException("Reselected row was not kept in view.");
            Console.WriteLine($"After reselection index={index} key={rows[index].Key} y={Y()} requests={requests}");

            double Y() => row.TransformToVisual(viewer).TransformPoint(new Point(0, 0)).Y;
        }
        finally { parent.Children.Remove(viewer); }
    }

    private static async Task CheckListShift(StackPanel parent, Client client)
    {
        var source = new ObservableCollection<Row>(Enumerable.Range(0, 1200).Select(i => new Row(i)));
        var list = new ListView
        {
            ItemsSource = source, Height = 108, Width = 180,
            ItemTemplate = (DataTemplate)Application.Current.Resources["ScrollRow"]
        };
        parent.Children.Insert(0, list);
        try
        {
            for (int n = 0; n < 30 && list.ContainerFromIndex(2) == null; n++) await Task.Delay(50);
            var row = (ListViewItem)list.ContainerFromIndex(2);
            var original = row.Content;
            row.Name = "PositionedRow";
            int lost = 0, changed = 0, requests = 0;
            row.Unloaded += (_, _) => lost++;
            row.DataContextChanged += (_, _) => changed++;
            row.BringIntoViewRequested += (_, _) => requests++;

            void Shift()
            {
                source.Insert(0, new Row(-1));
                if (list.IndexFromContainer(row) != 3) throw new InvalidOperationException("Expected index 3.");
                source.RemoveAt(0);
                if (list.IndexFromContainer(row) != 2 || !ReferenceEquals(list.ContainerFromIndex(2), row) ||
                    !ReferenceEquals(row.Content, original) || !ReferenceEquals(original, source[2]) || changed + lost != 0)
                    throw new InvalidOperationException("Expected a pure index change.");
            }

            var id = await client.Select("sdkName", row.Name);
            source.Add(new Row(1200));
            source.RemoveAt(1200);
            var first = await client.Visual(id, size: 1);
            Shift();
            await client.Visual(cursor: first.GetProperty("nextCursor").GetString(), error: "StaleElement");
            var fresh = await client.Select("sdkName", row.Name);
            await client.Visual(fresh);
            Shift();
            await client.Scroll(fresh, "StaleElement");
            if (id == fresh || requests != 0 || list.ContainerFromIndex(910) != null)
                throw new InvalidOperationException("Selection was reused or a stale request reached the list.");
            Console.WriteLine("ListView: tail preserved, index 2-3-2 revoked pending page and scroll before dispatch.");
        }
        finally { parent.Children.Remove(list); }
    }
}
