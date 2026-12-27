using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ContextChecks;

internal static class ScrollChecks
{
    internal static async Task Verify(StackPanel parent, Client client, bool prior)
    {
        var field = new Border { Name = "ScrollMarker", Height = 34, Width = 50, DataContext = new object() };
        var items = new StackPanel();
        items.Children.Add(new Border { Height = 430 });
        items.Children.Add(field);
        items.Children.Add(new Border { Height = 80 });
        var viewer = new ScrollViewer
        {
            Width = 190, Height = 100, Content = items, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        parent.Children.Insert(0, viewer);
        int requests = 0;
        string phase = "allow";
        field.BringIntoViewRequested += (_, e) =>
        {
            requests++;
            if (phase == "consume") e.Handled = true;
            if (phase == "recycle")
            {
                var original = field.DataContext;
                field.DataContext = new object();
                field.DataContext = original;
            }
        };
        try
        {
            await Task.Delay(160);
            string id = await client.Select("sdkName", field.Name);
            await client.Nested(id, prior ? "Unsupported" : "ScrollUnavailable");
            if (requests != 0 || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("A single viewport must reject nested scrolling before dispatch.");
            items.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Rect(0, 0, 50, 40) };
            await client.Scroll(id, "ScrollUnavailable");
            if (requests != 0 || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("An explicitly clipped selection must not scroll.");
            items.Clip = null;
            var moved = await client.Scroll(id);
            var after = moved.GetProperty("after");
            var location = field.TransformToVisual(viewer).TransformPoint(new Point(0, 0));
            if (moved.GetProperty("status").GetString() != "Scrolled" || requests != 1 ||
                moved.GetProperty("source").GetString() != "sdk" || viewer.VerticalOffset <= 0 ||
                Math.Abs(after.GetProperty("verticalOffset").GetDouble() - viewer.VerticalOffset) > .05 ||
                location.Y < -.05 || location.Y + field.ActualHeight > viewer.ViewportHeight + .05)
                throw new InvalidOperationException("The selected item was not brought into view.");
            var again = await client.Scroll(id);
            if (again.GetProperty("status").GetString() != "AlreadyVisible" || requests != 1)
                throw new InvalidOperationException("An already visible target caused a second action.");
            viewer.ChangeView(null, 0, null, true);
            await Task.Delay(150);
            phase = "consume";
            await client.Scroll(id, "ScrollNotConfirmed");
            if (requests != 2 || viewer.VerticalOffset != 0)
                throw new InvalidOperationException("An intercepted scroll must not be retried.");
            phase = "recycle";
            await client.Scroll(id, "ScrollInterrupted");
            if (requests != 3) throw new InvalidOperationException("Unexpected number of view requests.");
            await client.Scroll(id, "StaleElement");
        }
        finally { parent.Children.Remove(viewer); }
        await Recycled(parent, client, prior);
        if (!prior) await Nested(parent, client);
    }

    private static async Task Nested(StackPanel parent, Client client)
    {
        static ScrollViewer Layer(int height, int lead, FrameworkElement item)
        {
            var body = new StackPanel();
            body.Children.Add(new Border { Height = lead });
            body.Children.Add(item);
            body.Children.Add(new Border { Height = 210 });
            return new ScrollViewer
            {
                Height = height, Width = height + 75, Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        var field = new Border { Name = "NestedPin", Width = 48, Height = 27, DataContext = new object() };
        var inner = Layer(102, 315, field);
        var outer = Layer(156, 430, inner);
        int requests = 0;
        bool consume = false;
        field.BringIntoViewRequested += (_, e) => { requests++; e.Handled = consume; };
        parent.Children.Insert(0, outer);
        try
        {
            await Task.Delay(200);
            var id = await client.Select("sdkName", field.Name);
            await client.Scroll(id, "ScrollUnavailable");
            var body = (StackPanel)outer.Content;
            body.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Rect(0, 0, 100, 40) };
            await client.Nested(id, "ScrollUnavailable");
            body.Clip = null;
            var presenter = (ScrollContentPresenter)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent((UIElement)inner.Content);
            var standard = presenter.Clip;
            Console.WriteLine($"WinUI presenter: bounds={standard?.Rect}, transform={standard?.Transform?.GetType().Name}.");
            var narrowed = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Rect(0, 0, 5, 5) };
            presenter.Clip = narrowed;
            try
            {
                await client.Nested(id, "ScrollUnavailable");
                if (!ReferenceEquals(presenter.Clip, narrowed)) throw new InvalidOperationException("Test clip was replaced.");
            }
            finally { presenter.Clip = standard; }
            if (requests != 0 || inner.VerticalOffset != 0 || outer.VerticalOffset != 0)
                throw new InvalidOperationException("Implicit or clipped nested scroll reached the target.");
            var result = await client.Nested(id);
            var before = result.GetProperty("before");
            var after = result.GetProperty("after");
            if (requests != 1 || result.GetProperty("status").GetString() != "Scrolled" ||
                result.GetProperty("scope").GetString() != "nestedScrollViewports" ||
                result.GetProperty("source").GetString() != "sdk" ||
                before.GetProperty("verticalOffset").GetDouble() != 0 ||
                before.GetProperty("outer").GetProperty("verticalOffset").GetDouble() != 0 ||
                !Inside(inner, after) || !Inside(outer, after.GetProperty("outer")))
                throw new InvalidOperationException("One request must move both viewports and contain the target.");
            if ((await client.Nested(id)).GetProperty("status").GetString() != "AlreadyVisible" || requests != 1)
                throw new InvalidOperationException("Nested request was repeated.");
            outer.ChangeView(null, 0, null, true);
            await Task.Delay(180);
            consume = true;
            double stationary = inner.VerticalOffset;
            await client.Nested(id, "ScrollNotConfirmed");
            if (requests != 2 || outer.VerticalOffset != 0 || inner.VerticalOffset != stationary)
                throw new InvalidOperationException("A consumed nested request must not be retried.");
            consume = false;
            var last = await client.Nested(id);
            if (requests != 3 || last.GetProperty("status").GetString() != "Scrolled" ||
                !Inside(outer, last.GetProperty("after").GetProperty("outer")) || inner.VerticalOffset != stationary)
                throw new InvalidOperationException("Missing outer-only adjustment.");
            Console.WriteLine($"WinUI nested: inner={inner.VerticalOffset}, outer={outer.VerticalOffset}, requests={requests}.");
        }
        finally { parent.Children.Remove(outer); }

        bool Inside(ScrollViewer viewer, System.Text.Json.JsonElement position)
        {
            var p = field.TransformToVisual(viewer).TransformPoint(new Point(0, 0));
            var bounds = position.GetProperty("bounds");
            return viewer.VerticalOffset > 0 && position.GetProperty("offsetUnit").GetString() == "dip" &&
                Math.Abs(position.GetProperty("verticalOffset").GetDouble() - viewer.VerticalOffset) < .05 &&
                Math.Abs(bounds.GetProperty("y").GetDouble() - p.Y) < .05 &&
                p.Y >= -.05 && p.Y + field.ActualHeight <= viewer.ViewportHeight + .05;
        }
    }

    private sealed class Row;

    private static async Task Recycled(StackPanel parent, Client client, bool previous)
    {
        var rows = Enumerable.Range(0, 1200).Select(_ => new Row()).ToArray();
        var list = new ListView { Width = 180, Height = 108, ItemsSource = rows };
        parent.Children.Insert(0, list);
        try
        {
            await Task.Delay(320);
            if (list.ContainerFromIndex(910) != null || list.ContainerFromIndex(2) is not ListViewItem original ||
                !ReferenceEquals(original.Content, rows[2]))
                throw new InvalidOperationException("Expected a realized row and a distant unrealized row.");
            original.Name = "RecycledItem";
            string id = await client.Select("sdkName", original.Name);
            var started = await client.Visual(id, size: 1, error: previous ? "Unsupported" : null);
            if (list.ContainerFromIndex(910) != null) throw new InvalidOperationException("Lookup realized a distant row.");
            list.ScrollIntoView(rows[910]);
            await Task.Delay(350);
            int index = list.IndexFromContainer(original);
            if (index is < 895 or > 930 || !original.IsLoaded || !ReferenceEquals(original.Content, rows[index]))
                throw new InvalidOperationException("Expected reuse with a different row.");
            int requests = 0;
            original.BringIntoViewRequested += (_, _) => requests++;
            if (!previous) await client.Visual(cursor: started.GetProperty("nextCursor").GetString(), error: "StaleElement");
            await client.Scroll(id, "StaleElement");
            if (requests != 0) throw new InvalidOperationException("The previous row caused a request.");
            var fresh = await client.Select("sdkName", original.Name);
            var result = await client.Scroll(fresh);
            if (fresh == id || list.IndexFromContainer(original) != index ||
                !ReferenceEquals(original.Content, rows[index]) ||
                result.GetProperty("status").GetString() is not ("Scrolled" or "AlreadyVisible") || requests > 1)
                throw new InvalidOperationException("Scroll must keep the reselected row identity.");
            var before = await client.Visual(fresh, size: 1, error: previous ? "Unsupported" : null);
            var prior = original.Content;
            original.Content = new Row();
            original.Content = prior;
            if (!previous) await client.Visual(cursor: before.GetProperty("nextCursor").GetString(), error: "StaleElement");
            await client.Scroll(fresh, "StaleElement");
        }
        finally { parent.Children.Remove(list); }
    }
}
