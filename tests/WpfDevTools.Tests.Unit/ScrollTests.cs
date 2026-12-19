using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private const string ScrollTool = "scroll_to_element";

    [Fact]
    public void ScrollIsAnExplicitAttachedAction()
    {
        Assert.False(InspectionProtocol.IsPassiveRead("scroll"));
        Assert.True(InspectionProtocol.SupportsAttach("scroll"));
    }

    [WpfTheory]
    [InlineData("allow")]
    [InlineData("consume")]
    [InlineData("recycle")]
    [InlineData("removed")]
    public async Task ScrollRequiresAStableViewportAndTheOriginalData(string mode)
    {
        var panel = new StackPanel();
        var field = new Border { Name = "ScrollMarker", Height = 40, Width = 60, DataContext = new object() };
        var items = new StackPanel { Children = { new Border { Height = 450 }, field, new Border { Height = 120 } } };
        var view = new ScrollViewer
        {
            Width = 140, Height = 96, Content = items,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        panel.Children.Add(view);
        int requests = 0;
        object original = field.DataContext;
        field.RequestBringIntoView += (_, e) =>
        {
            requests++;
            if (mode == "consume") e.Handled = true;
            if (mode == "recycle")
            {
                field.DataContext = new object();
                field.DataContext = original;
            }
        };
        await WithPropertyTarget(panel, async (client, targetId, parentId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
            var marker = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                n => n.TryGetProperty("name", out var name) && name.GetString() == field.Name);
            string elementId = marker.GetProperty("elementId").GetString()!;
            var args = new { targetId, elementId };
            Assert.Equal(0, view.VerticalOffset);
            if (mode == "allow")
            {
                var refused = await client.Tool(ScrollTool, new { targetId, elementId, nested = true }, false);
                Assert.Equal("ScrollUnavailable", refused.GetProperty("code").GetString());
                Assert.Equal(0, requests);
            }
            if (mode == "removed") items.Children.Remove(field);
            var result = await client.Tool(ScrollTool, args, mode == "allow");
            Assert.Equal(mode == "removed" ? 0 : 1, requests);
            if (mode == "allow")
            {
                Assert.Equal("Scrolled", result.GetProperty("status").GetString());
                Assert.Equal(0, result.GetProperty("before").GetProperty("verticalOffset").GetDouble());
                var after = result.GetProperty("after");
                Assert.True(view.VerticalOffset > 0);
                Assert.Equal(view.VerticalOffset, after.GetProperty("verticalOffset").GetDouble(), 3);
                Assert.Equal(view.ViewportHeight, after.GetProperty("viewportHeight").GetDouble(), 3);
                var position = field.TransformToVisual(view).Transform(new Point());
                Assert.InRange(position.Y, -.05, view.ViewportHeight - field.ActualHeight + .05);
                var again = await client.Tool(ScrollTool, args);
                Assert.Equal("AlreadyVisible", again.GetProperty("status").GetString());
                Assert.Equal(1, requests);
            }
            else
            {
                string code = mode switch
                {
                    "consume" => "ScrollNotConfirmed",
                    "recycle" => "ScrollInterrupted",
                    _ => "StaleElement"
                };
                Assert.Equal(code, result.GetProperty("code").GetString());
                if (mode != "recycle") Assert.Equal(0, view.VerticalOffset);
            }
        });
    }

    [WpfFact]
    public async Task ScrollRejectsExplicitClippingInsideTheViewportBeforeAnyAction()
    {
        var field = new Border { Name = "Clipped", Height = 40, Width = 60 };
        var items = new StackPanel { Children = { new Border { Height = 420 }, field } };
        items.Clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, 60, 40));
        var view = new ScrollViewer { Width = 140, Height = 100, Content = items };
        int requests = 0;
        field.RequestBringIntoView += (_, _) => requests++;
        await WithPropertyTarget(new StackPanel { Children = { view } }, async (client, targetId, _) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
            var marker = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                n => n.TryGetProperty("name", out var name) && name.GetString() == field.Name);
            string elementId = marker.GetProperty("elementId").GetString()!;
            var error = await client.Tool(ScrollTool, new { targetId, elementId }, false);
            Assert.Equal("ScrollUnavailable", error.GetProperty("code").GetString());
            Assert.Equal(0, requests);
            Assert.Equal(0, view.VerticalOffset);
        });
    }

    [WpfFact]
    public async Task ScrollRefusesAnUncontainedTargetWithoutCallingItsHandler()
    {
        var panel = new StackPanel();
        int called = 0;
        panel.RequestBringIntoView += (_, _) => called++;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var failure = await client.Tool(ScrollTool, new { targetId, elementId }, false);
            Assert.Equal("ScrollUnavailable", failure.GetProperty("code").GetString());
            Assert.Equal(0, called);
        });
    }

    [WpfFact]
    public async Task ScrollRejectsTheRecycledContainerUntilItsNewItemIsSelected()
    {
        var rows = Enumerable.Range(0, 1200).Select(i => "test-" + i).ToArray();
        var list = new ListBox { Width = 180, Height = 108, ItemsSource = rows };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        var panel = new StackPanel { Children = { list } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var generator = list.ItemContainerGenerator;
            Assert.Null(generator.ContainerFromIndex(910));
            var cell = Assert.IsType<ListBoxItem>(generator.ContainerFromIndex(0));
            cell.Name = "ReusedItem";
            async Task<string> Select()
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "ListBoxItem" });
                var entry = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                    n => n.TryGetProperty("name", out var name) && name.GetString() == cell.Name);
                return entry.GetProperty("elementId").GetString()!;
            }
            string elementId = await Select();
            Assert.Same(rows[0], cell.DataContext);
            list.ScrollIntoView(rows[910]);
            await Task.Delay(200);
            int index = generator.IndexFromContainer(cell);
            Assert.InRange(index, 900, 930);
            Assert.Same(rows[index], cell.DataContext);
            Assert.True(cell.IsLoaded);
            int requests = 0;
            cell.RequestBringIntoView += (_, _) => requests++;
            var error = await client.Tool(ScrollTool, new { targetId, elementId }, false);
            Assert.Equal("StaleElement", error.GetProperty("code").GetString());
            Assert.Equal(0, requests);
            string fresh = await Select();
            Assert.NotEqual(elementId, fresh);
            var result = await client.Tool(ScrollTool, new { targetId, elementId = fresh });
            Assert.Contains(result.GetProperty("status").GetString(), new[] { "AlreadyVisible", "Scrolled" });
            Assert.Equal(index, generator.IndexFromContainer(cell));
            Assert.Same(rows[index], cell.DataContext);
            Assert.InRange(requests, 0, 1);
        });
    }
}
