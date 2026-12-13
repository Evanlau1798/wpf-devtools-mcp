using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ContextChecks;

internal static class ScrollChecks
{
    internal static async Task Verify(StackPanel parent, Client client)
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
        await Recycled(parent, client);
    }

    private sealed class Row;

    private static async Task Recycled(StackPanel parent, Client client)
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
            list.ScrollIntoView(rows[910]);
            await Task.Delay(350);
            int index = list.IndexFromContainer(original);
            if (index is < 895 or > 930 || !original.IsLoaded || !ReferenceEquals(original.Content, rows[index]))
                throw new InvalidOperationException("Expected reuse with a different row.");
            int requests = 0;
            original.BringIntoViewRequested += (_, _) => requests++;
            await client.Scroll(id, "StaleElement");
            if (requests != 0) throw new InvalidOperationException("The previous row caused a request.");
            var fresh = await client.Select("sdkName", original.Name);
            var result = await client.Scroll(fresh);
            if (fresh == id || list.IndexFromContainer(original) != index ||
                !ReferenceEquals(original.Content, rows[index]) ||
                result.GetProperty("status").GetString() is not ("Scrolled" or "AlreadyVisible") || requests > 1)
                throw new InvalidOperationException("Scroll must keep the reselected row identity.");
            var prior = original.Content;
            original.Content = new Row();
            original.Content = prior;
            await client.Scroll(fresh, "StaleElement");
        }
        finally { parent.Children.Remove(list); }
    }
}
