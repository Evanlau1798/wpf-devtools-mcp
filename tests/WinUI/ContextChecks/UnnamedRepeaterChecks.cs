using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;

namespace ContextChecks;

internal static class UnnamedRepeaterChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
    {
        var items = new ObservableCollection<object>(Enumerable.Range(0, 1200).Select(_ => new object()));
        var repeater = new ItemsRepeater
        {
            Name = "VisualRows",
            VerticalCacheLength = 6,
            ItemTemplate = (DataTemplate)Application.Current.Resources["ScrollRow"],
            ItemsSource = items
        };
        var viewer = View(repeater);
        parent.Children.Insert(0, viewer);
        try
        {
            for (int n = 0; n < 30 && repeater.TryGetElement(5) == null; n++) await Task.Delay(50);
            if (repeater.TryGetElement(5) is not Border { Name: "", IsLoaded: true } row ||
                row.Child is not TextBlock { Name: "NestedRowText" } child ||
                !ReferenceEquals(VisualTreeHelper.GetParent(row), repeater) ||
                !ReferenceEquals(VisualTreeHelper.GetParent(child), row) ||
                !ReferenceEquals(row.DataContext, items[5]) || repeater.TryGetElement(910) != null)
                throw new InvalidOperationException("The sample needs an unnamed direct realized row and no distant row.");

            string name = repeater.Name;
            int indexChanges = 0, prepared = 0, rowPrepared = 0, cleared = 0;
            int dataChanges = 0, requests = 0, unloaded = 0;
            repeater.ElementIndexChanged += (_, e) => { if (ReferenceEquals(e.Element, row)) indexChanges++; };
            repeater.ElementClearing += (_, e) => { if (ReferenceEquals(e.Element, row)) cleared++; };
            repeater.ElementPrepared += (_, e) =>
            {
                prepared++;
                if (ReferenceEquals(e.Element, row)) rowPrepared++;
            };
            row.DataContextChanged += (_, _) => dataChanges++;
            row.BringIntoViewRequested += (_, _) => requests++;
            row.Unloaded += (_, _) => unloaded++;

            await client.RepeaterRow(null, 5, "InvalidField");
            await client.RepeaterRow(name, -1, "InvalidField");
            await client.RepeaterRow(name, 5, "InvalidField", listName: "BoundChoices");
            await client.RepeaterRow(name, 910, "FieldNotFound");
            await client.RepeaterRow(name, int.MaxValue, "FieldNotFound");
            await client.RepeaterRow("NestedRowText", 5, "FieldNotFound");
            row.Name = "NamedOnly";
            await client.RepeaterRow(name, 5, "FieldNotFound");
            row.Name = "";

            var duplicate = new ItemsRepeater { Name = name };
            parent.Children.Add(duplicate);
            try
            {
                for (int n = 0; n < 30 && !duplicate.IsLoaded; n++) await Task.Delay(50);
                if (!duplicate.IsLoaded) throw new InvalidOperationException("The duplicate did not load.");
                await client.RepeaterRow(name, 5, "AmbiguousElement");
            }
            finally { parent.Children.Remove(duplicate); }

            // Attaching or removing the duplicate can schedule a cache layout.
            // Establish a quiet baseline before attributing preparation to inspection.
            var before = Counters();
            int quiet = 0;
            for (int n = 0; n < 20 && quiet < 3; n++)
            {
                await Task.Delay(75);
                var sample = Counters();
                quiet = sample == before ? quiet + 1 : 0;
                before = sample;
            }
            if (quiet < 3) throw new InvalidOperationException("Application layout did not settle.");

            var selected = await client.RepeaterRow(name, 5);
            var id = selected.GetProperty("elementId").GetString()!;
            if (selected.GetProperty("scope").GetString() != "visualSubtree")
                throw new InvalidOperationException("Wrong selection scope.");
            var first = await client.Visual(id, size: 1);
            RequireNode(first, "Border", null, 0);
            var cursor = first.GetProperty("nextCursor").GetString()!;
            var second = await client.Visual(cursor: cursor);
            RequireNode(second, "TextBlock", child.Name, 1);
            if (second.GetProperty("snapshotId").GetString() != first.GetProperty("snapshotId").GetString())
                throw new InvalidOperationException("Continuation changed the snapshot.");
            await client.Count(id, error: "StaleElement");
            await client.Tree(id, error: "StaleElement");
            await client.Inspect("get_dp_metadata", id, "Width", "StaleElement");
            await client.Read("get_viewmodel", id, stale: true);
            await client.Scroll(id, "StaleElement");
            if (before != Counters() || viewer.VerticalOffset != 0 || repeater.TryGetElement(910) != null)
                throw new InvalidOperationException($"Inspection counters changed from {before} to {Counters()}.");

            cursor = await Begin(id);
            int indexBefore = indexChanges, dataBefore = dataChanges;
            var lifetimeBefore = (rowPrepared, cleared, unloaded);
            items.Insert(0, new object());
            if (repeater.GetElementIndex(row) != 6) throw new InvalidOperationException("Expected row index 6.");
            items.RemoveAt(0);
            if (indexChanges - indexBefore != 2 || dataChanges != dataBefore ||
                (rowPrepared, cleared, unloaded) != lifetimeBefore ||
                !ReferenceEquals(row, repeater.TryGetElement(5)) || !ReferenceEquals(row.DataContext, items[5]))
                throw new InvalidOperationException("Expected a pure index round trip.");
            await Reject(id, cursor);

            id = await Select();
            cursor = await Begin(id);
            var previous = row.DataContext;
            row.DataContext = new object();
            if (ReferenceEquals(row.DataContext, previous) || !ReferenceEquals(repeater.TryGetElement(5), row))
                throw new InvalidOperationException("The same row must display a different context.");
            row.DataContext = previous;
            if (dataChanges - dataBefore != 2) throw new InvalidOperationException("Expected a data-only round trip.");
            await Reject(id, cursor);

            id = await Select();
            cursor = await Begin(id);
            var fresh = await Select();
            await client.Visual(cursor: cursor, error: "StaleCursor");
            await client.Visual(id, error: "StaleElement");
            if (id == fresh) throw new InvalidOperationException("Reselection reused the ID.");
            await client.Visual(fresh);

            cursor = await Begin(fresh);
            viewer.ChangeView(null, 910 * 32, null, true);
            for (int n = 0; n < 30 && repeater.TryGetElement(910) == null; n++) await Task.Delay(50);
            int recycledIndex = repeater.GetElementIndex(row);
            if (repeater.TryGetElement(910) == null || repeater.TryGetElement(5) != null || cleared == 0 ||
                recycledIndex < 0 || !ReferenceEquals(row, repeater.TryGetElement(recycledIndex)) ||
                !ReferenceEquals(row.DataContext, items[recycledIndex]))
                throw new InvalidOperationException("The application did not recycle and populate the original row.");
            await Reject(fresh, cursor);
            var recycled = (await client.RepeaterRow(name, recycledIndex)).GetProperty("elementId").GetString()!;
            cursor = await Begin(recycled);

            var replacement = new ItemsRepeater { Name = name, ItemsSource = items, ItemTemplate = repeater.ItemTemplate };
            parent.Children.Remove(viewer);
            viewer = View(replacement);
            parent.Children.Insert(0, viewer);
            for (int n = 0; n < 30 && replacement.TryGetElement(0) == null; n++) await Task.Delay(50);
            if (replacement.TryGetElement(0) == null || repeater.IsLoaded || requests != 0)
                throw new InvalidOperationException($"Replacement did not settle: element={replacement.TryGetElement(0) != null}, old loaded={repeater.IsLoaded}, requests={requests}.");
            await Reject(recycled, cursor);
            var newId = (await client.RepeaterRow(name, 0)).GetProperty("elementId").GetString()!;
            if (newId == recycled) throw new InvalidOperationException("A same-named repeater stole an old ID.");
            await client.Visual(newId);

            var unsupported = new ItemsRepeater
            {
                Name = name,
                ItemsSource = new[] { new object() },
                ItemTemplate = (DataTemplate)XamlReader.Load("""
                    <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                        <ContentControl Width="64" Height="32" />
                    </DataTemplate>
                    """)
            };
            parent.Children.Remove(viewer);
            viewer = View(unsupported);
            parent.Children.Insert(0, viewer);
            for (int n = 0; n < 30 && unsupported.TryGetElement(0) is not FrameworkElement { IsLoaded: true }; n++)
                await Task.Delay(50);
            if (unsupported.TryGetElement(0) is not ContentControl { IsLoaded: true, Name: "" } other ||
                !ReferenceEquals(VisualTreeHelper.GetParent(other), unsupported))
                throw new InvalidOperationException("Expected a loaded, direct, unsupported row type.");
            await client.RepeaterRow(name, 0, "FieldNotFound");

            Console.WriteLine($"Unnamed repeater: structure, scope, 5→6→5, data round trip, recycling to {recycledIndex}, same-name replacement and reselection.");

            (int Prepared, int Cleared, int Data, int Requests, int Unloaded, int IndexChanges) Counters() =>
                (prepared, cleared, dataChanges, requests, unloaded, indexChanges);

            async Task<string> Select() =>
                (await client.RepeaterRow(name, 5)).GetProperty("elementId").GetString()!;

            async Task<string> Begin(string elementId) =>
                (await client.Visual(elementId, size: 1)).GetProperty("nextCursor").GetString()!;

            async Task Reject(string elementId, string pending)
            {
                await client.Visual(cursor: pending, error: "StaleElement");
                await client.Visual(elementId, error: "StaleElement");
            }
        }
        finally { parent.Children.Remove(viewer); }
    }

    private static ScrollViewer View(ItemsRepeater repeater) => new()
    {
        Content = repeater, Width = 180, Height = 100,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    private static void RequireNode(JsonElement page, string type, string? name, int depth)
    {
        var nodes = page.GetProperty("nodes");
        var node = nodes[0];
        if (page.GetProperty("source").GetString() != "sdk" || nodes.GetArrayLength() != 1 ||
            node.GetProperty("type").GetString() != type || node.GetProperty("depth").GetInt32() != depth ||
            (node.TryGetProperty("name", out var label) ? label.GetString() : null) != name ||
            node.TryGetProperty("elementId", out var childId) && childId.ValueKind != JsonValueKind.Null)
            throw new InvalidOperationException("Wrong SDK visual node or actionable child.");
    }
}
