using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Collections;

namespace ContextChecks;

internal static class UnnamedListChecks
{
    private const string Name = "ListVisualRows";

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var items = new ObservableCollection<object>(Enumerable.Range(0, 1200).Select(_ => new object()));
        var list = Create(items);
        parent.Children.Insert(0, list);
        try
        {
            var row = await Wait(list, 5);
            if (!ReferenceEquals(row.Content, items[5]) || list.ContainerFromIndex(910) != null)
                throw new InvalidOperationException("Expected realized sixth item and no distant container.");
            int changes = 0, data = 0, unloaded = 0, requests = 0, prepared = 0, vector = 0;
            row.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => changes++);
            row.DataContextChanged += (_, _) => data++;
            row.Unloaded += (_, _) => unloaded++;
            row.BringIntoViewRequested += (_, _) => requests++;
            list.ContainerContentChanging += (_, _) => prepared++;
            list.Items.VectorChanged += (_, _) => vector++;
            await client.RepeaterRow(Name, -1, "InvalidField");
            await client.RepeaterRow(Name, 5, "InvalidField", listName: Name);
            await client.RepeaterRow(Name, 910, "FieldNotFound");
            await client.RepeaterRow(Name, int.MaxValue, "FieldNotFound");
            row.Name = "NamedListRow";
            await client.RepeaterRow(Name, 5, "FieldNotFound");
            row.Name = "";
            var ambiguous = new ItemsRepeater { Name = Name };
            parent.Children.Add(ambiguous);
            try
            {
                for (int n = 0; n < 30 && !ambiguous.IsLoaded; n++) await Task.Delay(30);
                await client.RepeaterRow(Name, 5, "AmbiguousElement");
            }
            finally { parent.Children.Remove(ambiguous); }
            await Task.Delay(250);

            var before = Counters();
            var id = await Select();
            var first = await client.Visual(id, size: 1);
            var root = first.GetProperty("nodes")[0];
            if (root.GetProperty("type").GetString() != "ListViewItem" ||
                root.GetProperty("depth").GetInt32() != 0 || root.TryGetProperty("name", out var name) &&
                name.ValueKind != JsonValueKind.Null)
                throw new InvalidOperationException("Wrong visual root.");
            var page = first;
            var nodes = new List<JsonElement>();
            do
            {
                if (page.GetProperty("snapshotId").GetString() != first.GetProperty("snapshotId").GetString() ||
                    page.GetProperty("nodes").EnumerateArray().Any(n => n.TryGetProperty("elementId", out var child) &&
                        child.ValueKind != JsonValueKind.Null))
                    throw new InvalidOperationException("Wrong snapshot or actionable child.");
                nodes.AddRange(page.GetProperty("nodes").EnumerateArray());
                if (!page.TryGetProperty("nextCursor", out var continuation) || continuation.ValueKind != JsonValueKind.String) break;
                page = await client.Visual(cursor: continuation.GetString());
            } while (true);
            var expected = Shape(row).ToArray();
            if (nodes.Count != expected.Length || nodes.Where((node, index) =>
                node.GetProperty("type").GetString() != expected[index].Type ||
                node.GetProperty("depth").GetInt32() != expected[index].Depth ||
                (node.TryGetProperty("name", out var label) ? label.GetString() : null) != expected[index].Name).Any())
                throw new InvalidOperationException("SDK visual rows differ from the application's actual subtree: " +
                    JsonSerializer.Serialize(nodes) + " expected " + string.Join(", ", expected));
            await client.Count(id, error: "StaleElement");
            await client.Tree(id, error: "StaleElement");
            await client.Inspect("get_dp_metadata", id, "Width", "StaleElement");
            await client.Read("get_viewmodel", id, stale: true);
            await client.Scroll(id, "StaleElement");
            if (Counters() != before || list.ContainerFromIndex(910) != null)
                throw new InvalidOperationException($"Inspection disturbed realization: {before} -> {Counters()}.");

            var cursor = await Begin(id);
            var content = row.Content;
            items.Insert(0, new object());
            if (list.IndexFromContainer(row) != 6) throw new InvalidOperationException("Missing shift to 6.");
            items.RemoveAt(0);
            if (list.IndexFromContainer(row) != 5 || !ReferenceEquals(list.ContainerFromIndex(5), row) ||
                !ReferenceEquals(row.Content, content) || changes != before.Changes || data != before.Data ||
                unloaded != before.Unloaded || vector - before.Vector != 2)
                throw new InvalidOperationException("Expected pure index-only round trip.");
            await Reject(id, cursor);
            id = await Select();
            cursor = await Begin(id);
            row.Content = new object();
            row.Content = content;
            if (changes - before.Changes != 2 || !ReferenceEquals(list.ContainerFromIndex(5), row))
                throw new InvalidOperationException("Missing content-only round trip.");
            await Reject(id, cursor);

            id = await Select();
            cursor = await Begin(id);
            var context = row.DataContext;
            row.DataContext = new object();
            row.DataContext = context;
            await Reject(id, cursor);

            id = await Select();
            cursor = await Begin(id);
            string fresh = await Select();
            if (fresh == id) throw new InvalidOperationException("Reselection reused identity.");
            await client.Visual(cursor: cursor, error: "StaleCursor");
            await client.Visual(id, error: "StaleElement");

            cursor = await Begin(fresh);
            list.ScrollIntoView(items[910]);
            await Wait(list, 910);
            for (int n = 0; n < 40 && list.ContainerFromIndex(5) != null; n++) await Task.Delay(50);
            if (list.ContainerFromIndex(5) != null) throw new InvalidOperationException("Old index is still realized.");
            await Reject(fresh, cursor);
            int recycled = list.IndexFromContainer(row);
            if (recycled < 0 || recycled == 5 || !ReferenceEquals(list.ContainerFromIndex(recycled), row) ||
                !ReferenceEquals(row.Content, items[recycled]))
                throw new InvalidOperationException("The original container was not repopulated at another index.");
            Console.WriteLine($"ListView after scrolling, original index={recycled}, unload={unloaded}, content={changes}, phases={prepared}");
            var far = (await client.RepeaterRow(Name, 910)).GetProperty("elementId").GetString()!;
            cursor = await Begin(far);
            var replacement = Create(items);
            parent.Children.Remove(list);
            list = replacement;
            parent.Children.Insert(0, list);
            await Wait(list, 5);
            await Reject(far, cursor);
            await client.Visual(await Select());

            parent.Children.Remove(list);
            list = Create(items.ToList());
            parent.Children.Insert(0, list);
            await Wait(list, 5);
            await client.RepeaterRow(Name, 5, "FieldNotFound");

            parent.Children.Remove(list);
            list = Create(null);
            foreach (var item in items) list.Items.Add(item);
            parent.Children.Insert(0, list);
            await Wait(list, 5);
            id = await Select();
            cursor = await Begin(id);
            list.Items.Insert(0, new object());
            list.Items.RemoveAt(0);
            await Reject(id, cursor);
            Console.WriteLine("Unnamed ListView: direct and observable sources, structure/scope, ambiguity, index/content/context round trips, scrolling, replacement and reselection.");

            (int Changes, int Data, int Unloaded, int Requests, int Prepared, int Vector) Counters() =>
                (changes, data, unloaded, requests, prepared, vector);
            async Task<string> Select() => (await client.RepeaterRow(Name, 5)).GetProperty("elementId").GetString()!;
            async Task<string> Begin(string elementId) =>
                (await client.Visual(elementId, size: 1)).GetProperty("nextCursor").GetString()!;
            async Task Reject(string elementId, string pending)
            {
                await client.Visual(cursor: pending, error: "StaleElement");
                await client.Visual(elementId, error: "StaleElement");
            }
        }
        finally { parent.Children.Remove(list); }
    }

    private static IEnumerable<(string Type, string? Name, int Depth)> Shape(DependencyObject node, int depth = 0)
    {
        yield return (node.GetType().Name, node is FrameworkElement { Name.Length: > 0 } named ? named.Name : null, depth);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Shape(VisualTreeHelper.GetChild(node, i), depth + 1))
                yield return child;
    }

    private static ListView Create(object? items) => new()
    {
        Name = Name, Width = 240, Height = 280, ItemsSource = items,
        ItemTemplate = (DataTemplate)Application.Current.Resources["ScrollRow"]
    };

    private static async Task<ListViewItem> Wait(ListView list, int index)
    {
        for (int n = 0; n < 40 && list.ContainerFromIndex(index) is not ListViewItem { IsLoaded: true }; n++)
            await Task.Delay(50);
        if (list.ContainerFromIndex(index) is not ListViewItem { IsLoaded: true, Name: "" } item ||
            item.GetType() != typeof(ListViewItem) || list.IndexFromContainer(item) != index ||
            !ReferenceEquals(VisualTreeHelper.GetParent(item), list.ItemsPanelRoot))
            throw new InvalidOperationException($"Missing direct standard realized list container {index}.");
        return item;
    }
}
