using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class LayoutProbe : Border
    {
        internal int Measures, Arranges, Reads;
        public new double ActualWidth { get { Reads++; return 999; } }

        protected override Size MeasureOverride(Size availableSize)
        {
            Measures++;
            return base.MeasureOverride(availableSize);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Arranges++;
            return base.ArrangeOverride(finalSize);
        }
    }

    [WpfFact]
    public async Task LayoutAndClippingKeepSizeCoordinateSpaceAndOcclusionSeparate()
    {
        var element = new LayoutProbe
        {
            Name = "Left", Width = 120, Height = 64, Margin = new Thickness(3),
            Clip = new RectangleGeometry(new Rect(7, 6, 96, 40))
        };
        var view = new Canvas { Width = 110, Height = 80, ClipToBounds = true, Children = { element } };
        Canvas.SetLeft(element, 13);
        Canvas.SetTop(element, 7);
        Canvas.SetLeft(view, 20);
        Canvas.SetTop(view, 10);
        var root = new Canvas { Height = 100, Children = { view } };
        var panel = new StackPanel { Children = { root } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            var window = Window.GetWindow(element);
            var origin = root.TranslatePoint(new Point(), window);
            async Task Check(Rect box, Rect? clipped, bool ancestorClip = true)
            {
                root.UpdateLayout();
                var before = (element.Measures, element.Arranges, element.Reads);
                var args = new { targetId, elementId };
                var layout = await client.Tool("get_layout_info", args);
                Assert.Equal("wpf", layout.GetProperty("framework").GetString());
                Assert.Equal("dip", layout.GetProperty("unit").GetString());
                Assert.True(layout.GetProperty("isMeasureValid").GetBoolean());
                Assert.True(layout.GetProperty("isArrangeValid").GetBoolean());
                Assert.Equal(VisualTreeHelper.GetDpi(element).DpiScaleX, layout.GetProperty("dpiScaleX").GetDouble());
                foreach (var name in new[] { "actual", "desired", "render" })
                {
                    var size = layout.GetProperty(name);
                    Assert.Equal(name == "desired" ? 126d : 120d, size.GetProperty("width").GetDouble());
                    Assert.Equal(name == "desired" ? 70d : 64d, size.GetProperty("height").GetDouble());
                }
                void Bounds(JsonElement actual, Rect expected)
                {
                    Assert.Equal(origin.X + expected.X, actual.GetProperty("x").GetDouble(), 5);
                    Assert.Equal(origin.Y + expected.Y, actual.GetProperty("y").GetDouble(), 5);
                    Assert.Equal(expected.Width, actual.GetProperty("width").GetDouble(), 5);
                    Assert.Equal(expected.Height, actual.GetProperty("height").GetDouble(), 5);
                }
                Bounds(layout.GetProperty("windowBounds"), box);
                var screen = element.PointToScreen(new Point());
                var screenOrigin = layout.GetProperty("screenOriginPixels");
                Assert.Equal(screen.X, screenOrigin.GetProperty("x").GetDouble(), 5);
                Assert.Equal(screen.Y, screenOrigin.GetProperty("y").GetDouble(), 5);
                var clip = await client.Tool("get_clipping_info", args);
                Assert.Equal("Unknown", clip.GetProperty("occlusion").GetString());
                Assert.Equal(clipped == null, clip.GetProperty("empty").GetBoolean());
                if (clipped != null) Bounds(clip.GetProperty("intersectionBounds"), clipped.Value);
                else Assert.Equal(JsonValueKind.Null, clip.GetProperty("intersectionBounds").ValueKind);
                var layers = clip.GetProperty("clips").EnumerateArray().ToArray();
                Assert.Contains(layers, row => row.GetProperty("distance").GetInt32() == 0);
                Assert.Equal(ancestorClip, layers.Any(row => row.GetProperty("distance").GetInt32() == 1));
                Assert.Equal(before, (element.Measures, element.Arranges, element.Reads));
            }

            await Check(new Rect(36, 20, 120, 64), new Rect(43, 26, 87, 40));
            element.RenderTransform = new TranslateTransform(87, -22);
            await Check(new Rect(123, -2, 120, 64), null);
            element.RenderTransform = new ScaleTransform(.5, 2);
            await Check(new Rect(36, 20, 60, 128), new Rect(39.5, 32, 48, 58));
            element.RenderTransform = new RotateTransform(90);
            await Check(new Rect(-28, 20, 64, 120), new Rect(20, 27, 10, 63));
            element.RenderTransform = Transform.Identity;
            view.ClipToBounds = false;
            view.Children.Add(new Border { Background = Brushes.Black, Width = 180, Height = 90 });
            await Check(new Rect(36, 20, 120, 64), new Rect(43, 26, 96, 40), false);
            Assert.Equal(0, element.Reads);
            element.DataContext = new object();
            foreach (var method in new[] { "get_layout_info", "get_clipping_info" })
            {
                var rejected = await client.Tool(method, new { targetId, elementId }, false);
                Assert.Equal("StaleElement", rejected.GetProperty("code").GetString());
                Assert.False(rejected.TryGetProperty("actual", out JsonElement _));
            }
        });
    }

    [WpfFact]
    public void LayoutPendingDoesNotForceMeasurementOrReturnOutdatedBounds()
    {
        var w = CreateWindow();
        try
        {
            var node = new LayoutProbe { Width = 90, Height = 24 };
            w.Content = node;
            w.UpdateLayout();
            var inspector = new WpfDevTools.Inspector.WindowInspection(w);
            var id = Assert.Single(inspector.VisualTree(null, new(Filter: "LayoutProbe"), default).Page!.Nodes).ElementId;
            node.Width = 110;
            node.InvalidateMeasure();
            Assert.False(node.IsMeasureValid);
            var before = (node.Measures, node.Arranges, node.Reads);
            var result = inspector.Diagnose("layout", id, new(null), default);
            Assert.Null(result.Error);
            var raw = JsonSerializer.SerializeToElement(result).GetProperty("Layout");
            Assert.False(raw.GetProperty("IsMeasureValid").GetBoolean());
            foreach (string key in new[] { "Actual", "Desired", "Render", "WindowBounds", "ScreenOriginPixels" })
                Assert.Equal(JsonValueKind.Null, raw.GetProperty(key).ValueKind);
            Assert.Equal("LayoutPending", inspector.Diagnose("clipping", id, new(null), default).Error);
            Assert.False(node.IsMeasureValid);
            Assert.Equal(before, (node.Measures, node.Arranges, node.Reads));
        }
        finally { w.Close(); }
    }

    [WpfFact]
    public async Task ClippingIntersectsFilledGeometryInsteadOfOverlappingRectangles()
    {
        var shape = new EllipseGeometry(new Point(40, 40), 40, 40);
        var child = new Border { Name = "Left", Width = 80, Height = 80, Clip = shape };
        var parent = new Canvas { Height = 80, Children = { child },
            Clip = new RectangleGeometry(new Rect(0, 0, 6, 6)) };
        await WithPropertyTarget(new StackPanel { Children = { parent } }, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            async Task<JsonElement> Read()
            {
                parent.UpdateLayout();
                return await client.Tool("get_clipping_info", new { targetId, elementId });
            }
            var corner = await Read();
            Assert.True(corner.GetProperty("empty").GetBoolean());
            Assert.Equal("EllipseGeometry", corner.GetProperty("clips")[0].GetProperty("shape").GetString());
            parent.Clip = new RectangleGeometry(new Rect(34, 34, 6, 6));
            var middle = await Read();
            Assert.False(middle.GetProperty("empty").GetBoolean());
            Assert.Equal(6, middle.GetProperty("intersectionBounds").GetProperty("width").GetDouble(), 3);
            child.Clip = Geometry.Parse("M0,0 H80 V12 H12 V80 H0 Z");
            Assert.True((await Read()).GetProperty("empty").GetBoolean());
            child.Clip = new RectangleGeometry(new Rect(0, 0, 10, 10), 0, 0, new TranslateTransform(32, 32));
            Assert.False((await Read()).GetProperty("empty").GetBoolean());
            child.Visibility = Visibility.Hidden;
            var hidden = await Read();
            Assert.False(hidden.GetProperty("isVisible").GetBoolean());
            Assert.False(hidden.GetProperty("empty").GetBoolean());
        });
    }

    [WpfFact]
    public async Task LayoutReportsCollapsedAncestorSeparatelyFromPendingWork()
    {
        var target = new Border { Name = "Left", Width = 70, Height = 40 };
        var parent = new Canvas { Children = { target } };
        await WithPropertyTarget(new StackPanel { Children = { parent } }, async (client, targetId, _) =>
        {
            var id = (await AppearanceIds(client, targetId))["Left"];
            var args = new { targetId, elementId = id };
            parent.Visibility = Visibility.Collapsed;
            parent.UpdateLayout();
            var facts = await client.Tool("get_layout_info", args);
            Assert.False(facts.GetProperty("pathValid").GetBoolean());
            Assert.Equal(1, facts.GetProperty("collapsedDistance").GetInt32());
            Assert.Equal(JsonValueKind.Null, facts.GetProperty("windowBounds").ValueKind);
            var unavailable = await client.Tool("get_clipping_info", args, false);
            Assert.Equal("LayoutCollapsed", unavailable.GetProperty("code").GetString());
            parent.Visibility = Visibility.Visible;
            parent.UpdateLayout();
            var shown = await client.Tool("get_layout_info", args);
            Assert.Equal(JsonValueKind.Null, shown.GetProperty("collapsedDistance").ValueKind);
            Assert.True(shown.GetProperty("pathValid").GetBoolean());
        });
    }

    [WpfFact]
    public async Task ClippingSeparatesTheClientEdgeAndAnEmptyOrOversizedClip()
    {
        var child = new Border { Name = "Left", Width = 30, Height = 30 };
        var canvas = new Canvas { Height = 80, Children = { child } };
        Canvas.SetLeft(child, -12);
        await WithPropertyTarget(new StackPanel { Children = { canvas } }, async (client, targetId, _) =>
        {
            var id = (await AppearanceIds(client, targetId))["Left"];
            var args = new { targetId, elementId = id };
            var initial = await client.Tool("get_clipping_info", args);
            var overlap = initial.GetProperty("intersectionBounds");
            Assert.Equal(18, overlap.GetProperty("width").GetDouble(), 4);
            Assert.Equal(540, initial.GetProperty("area").GetDouble(), 4);
            Assert.Equal(initial.GetProperty("clientBounds").GetProperty("x").GetDouble(),
                overlap.GetProperty("x").GetDouble(), 4);
            child.Clip = Geometry.Empty;
            canvas.UpdateLayout();
            var missing = await client.Tool("get_clipping_info", args);
            Assert.True(missing.GetProperty("empty").GetBoolean());
            var figure = new PathFigure { IsClosed = true };
            var points = new PolyLineSegment();
            for (int n = 0; n < 2050; n++) points.Points.Add(new Point(n / 100d, 8 + n % 2));
            figure.Segments.Add(points);
            child.Clip = new PathGeometry { Figures = { figure } };
            canvas.UpdateLayout();
            var limit = await client.Tool("get_clipping_info", args, false);
            Assert.Equal("LayoutLimit", limit.GetProperty("code").GetString());
            Assert.False(limit.TryGetProperty("clips", out JsonElement _));
        });
    }

    [WpfFact]
    public async Task ClippingIncludesRealScrollViewportAtBothOffsets()
    {
        var child = new Border { Name = "Left", Width = 80, Height = 60 };
        var scroller = new ScrollViewer
        {
            Width = 100, Height = 52, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = new StackPanel { Children = { child, new Border { Height = 100 } } }
        };
        await WithPropertyTarget(new StackPanel { Children = { scroller } }, async (client, targetId, _) =>
        {
            var elementId = (await AppearanceIds(client, targetId))["Left"];
            foreach (double offset in new[] { 0, 35, 80 })
            {
                scroller.ScrollToVerticalOffset(offset);
                scroller.UpdateLayout();
                Assert.Equal(offset, scroller.VerticalOffset);
                var clip = await client.Tool("get_clipping_info", new { targetId, elementId });
                var expected = Math.Max(0, Math.Min(60 - offset, scroller.ViewportHeight));
                Assert.Equal(expected == 0, clip.GetProperty("empty").GetBoolean());
                if (expected > 0)
                    Assert.Equal(expected, clip.GetProperty("intersectionBounds").GetProperty("height").GetDouble(), 4);
                Assert.Contains(clip.GetProperty("clips").EnumerateArray(),
                    c => c.GetProperty("type").GetString() == "ScrollContentPresenter");
            }
        });
    }
}
