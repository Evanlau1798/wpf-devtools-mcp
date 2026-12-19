using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("both")]
    [InlineData("outerOnly")]
    [InlineData("scaled")]
    [InlineData("inside")]
    [InlineData("intercept")]
    [InlineData("changing")]
    [InlineData("clip")]
    [InlineData("tooLarge")]
    [InlineData("third")]
    public async Task NestedScrollChecksBothViewportsAfterOneRequest(string mode)
    {
        var cell = new Border { Name = "TargetRow", Width = 46, Height = 24, DataContext = new object() };
        if (mode == "scaled") cell.LayoutTransform = new ScaleTransform(1.25, 1.5);
        var rows = new StackPanel
        {
            Children =
            {
                new Border { Height = mode is "inside" or "outerOnly" ? 5 : 360 },
                cell, new Border { Height = 140 }
            }
        };
        static ScrollViewer View(FrameworkElement body, double width, double height) => new()
        {
            Width = width, Height = height, Content = body, BorderThickness = new Thickness(),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var inner = View(rows, 126, 84);
        var block = new StackPanel
        {
            Children = { new Border { Height = mode == "inside" ? 5 : 246 }, inner, new Border { Height = 180 } }
        };
        if (mode == "clip") block.Clip = new RectangleGeometry(new Rect(0, 0, 168, 10));
        var outer = View(block, 168, mode == "tooLarge" ? 16 : 130);
        var root = new StackPanel { Children = { mode == "third" ? View(outer, 190, 150) : outer } };
        int requests = 0;
        cell.RequestBringIntoView += (_, e) =>
        {
            requests++;
            if (mode == "intercept") e.Handled = true;
            if (mode == "changing")
            {
                object prior = cell.DataContext;
                cell.DataContext = new object();
                cell.DataContext = prior;
            }
        };
        await WithPropertyTarget(root, async (client, targetId, _) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
            var match = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                n => n.TryGetProperty("name", out var name) && name.GetString() == cell.Name);
            string elementId = match.GetProperty("elementId").GetString()!;
            var narrow = await client.Tool(ScrollTool, new { targetId, elementId }, false);
            Assert.Equal("ScrollUnavailable", narrow.GetProperty("code").GetString());
            Assert.Equal(0, requests);
            Assert.Equal(0, inner.VerticalOffset);
            Assert.Equal(0, outer.VerticalOffset);
            bool reject = mode is "clip" or "third" or "tooLarge";
            bool allowed = !reject && mode is not ("intercept" or "changing");
            var args = new { targetId, elementId, nested = true };
            var result = await client.Tool(ScrollTool, args, allowed);
            if (!allowed)
            {
                string code = reject ? "ScrollUnavailable" : mode == "changing" ? "ScrollInterrupted" : "ScrollNotConfirmed";
                Assert.Equal(code, result.GetProperty("code").GetString());
                Assert.Equal(reject ? 0 : 1, requests);
                if (mode != "changing")
                {
                    Assert.Equal(0, inner.VerticalOffset);
                    Assert.Equal(0, outer.VerticalOffset);
                }
                return;
            }

            Assert.Equal(mode == "inside" ? "AlreadyVisible" : "Scrolled", result.GetProperty("status").GetString());
            Assert.Equal("nestedScrollViewports", result.GetProperty("scope").GetString());
            Assert.Equal("unknown", result.GetProperty("occlusion").GetString());
            var before = result.GetProperty("before");
            Assert.Equal(0, before.GetProperty("verticalOffset").GetDouble());
            Assert.Equal(0, before.GetProperty("outer").GetProperty("verticalOffset").GetDouble());
            var after = result.GetProperty("after");
            Check(inner, after);
            Check(outer, after.GetProperty("outer"));
            if (mode == "outerOnly") Assert.Equal(0, inner.VerticalOffset);
            else if (mode != "inside") Assert.True(inner.VerticalOffset > 0);
            if (mode != "inside") Assert.True(outer.VerticalOffset > 0);
            Assert.Equal(mode == "inside" ? 0 : 1, requests);
            var second = await client.Tool(ScrollTool, args);
            Assert.Equal("AlreadyVisible", second.GetProperty("status").GetString());
            Assert.Equal(mode == "inside" ? 0 : 1, requests);

            void Check(ScrollViewer owner, JsonElement position)
            {
                var bounds = position.GetProperty("bounds");
                Assert.Equal("dip", position.GetProperty("offsetUnit").GetString());
                Assert.Equal(owner.VerticalOffset, position.GetProperty("verticalOffset").GetDouble(), 3);
                Assert.Equal(owner.ViewportHeight, position.GetProperty("viewportHeight").GetDouble(), 3);
                var origin = cell.TranslatePoint(new Point(), owner);
                var corner = cell.TranslatePoint(new Point(cell.ActualWidth, cell.ActualHeight), owner);
                Assert.InRange(origin.Y, -.05, owner.ViewportHeight + .05);
                Assert.InRange(corner.Y, 0, owner.ViewportHeight + .05);
                Assert.Equal(origin.Y, bounds.GetProperty("y").GetDouble(), 3);
                Assert.Equal(mode == "scaled" ? 36 : 24, bounds.GetProperty("height").GetDouble(), 3);
                Assert.Equal(mode == "scaled" ? 57.5 : 46, bounds.GetProperty("width").GetDouble(), 3);
            }
        });
    }
}
