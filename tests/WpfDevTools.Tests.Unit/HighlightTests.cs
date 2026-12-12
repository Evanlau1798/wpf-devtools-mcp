using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class ExistingDecoration(UIElement target) : Adorner(target);

    [WpfFact]
    public async Task HighlightIsRemovedWhenWindowCloses()
    {
        var window = CreateWindow();
        try
        {
            var button = new Button { Name = "Save", Width = 50, Height = 24 };
            window.Content = button;
            window.UpdateLayout();
            await Until(() => button.IsLoaded);
            var layer = AdornerLayer.GetAdornerLayer(button);
            var scope = new WpfDevTools.Inspector.WindowInspection(window);
            var id = Assert.Single(scope.Summarize().Elements).ElementId;
            Assert.Equal("Added", scope.Highlight(id, 30000, default));
            Assert.Single(layer.GetAdorners(button)!);
            window.Close();
            Assert.Null(layer.GetAdorners(button));
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [WpfFact]
    public async Task HighlightIsVisibleOnOnlyTheChosenInstanceAndLeavesInputAndExistingAdornersAlone()
    {
        var left = new Button { Name = "Left", Width = 86, Height = 48, RenderTransform = new RotateTransform(7) };
        var right = new Button { Name = "Right", Width = 94, Height = 32 };
        await WithPropertyTarget(new StackPanel { Children = { left, right } }, async (client, targetId, _) =>
        {
            var window = Window.GetWindow(left);
            var layer = AdornerLayer.GetAdornerLayer(left);
            var existing = new ExistingDecoration(left) { IsHitTestVisible = false };
            layer.Add(existing);
            window.UpdateLayout();
            var ids = await AppearanceIds(client, targetId);
            var args = new { targetId, elementId = ids["Left"] };
            var focus = FocusManager.GetFocusedElement(window);
            var point = left.TranslatePoint(new Point(2, 2), window);
            var hit = window.InputHitTest(point);
            Assert.NotNull(hit);
            var watch = Stopwatch.StartNew();
            var started = await client.Tool("highlight_element", args);
            Assert.Equal("Added", started.GetProperty("status").GetString());
            Assert.Equal(2000, started.GetProperty("duration").GetInt32());
            await Until(() => layer.GetAdorners(left)?.Length == 2);
            var ring = Assert.Single(layer.GetAdorners(left)!, item => item != existing);
            await Until(() => ring.IsVisible && ring.IsArrangeValid && VisualTreeHelper.GetDrawing(ring) != null);
            Assert.False(ring.IsHitTestVisible);
            Assert.False(ring.Focusable);
            Assert.Equal(left.RenderSize, ring.RenderSize);
            Assert.True((ring.TranslatePoint(new Point(2, 2), window) - point).Length < .001);
            Assert.Same(hit, window.InputHitTest(point));
            Assert.Same(focus, FocusManager.GetFocusedElement(window));
            Assert.Null(layer.GetAdorners(right));
            var drawing = VisualTreeHelper.GetDrawing(ring)!;
            var colors = drawing.Children.OfType<GeometryDrawing>()
                .Select(item => ((SolidColorBrush)item.Pen.Brush).Color).ToArray();
            Assert.Contains(Colors.Black, colors);
            Assert.Contains(Colors.White, colors);
            await Until(() => layer.GetAdorners(left)?.Length == 1);
            Assert.True(watch.ElapsedMilliseconds >= 1900);
            Assert.Same(existing, Assert.Single(layer.GetAdorners(left)!));
            Assert.False(ring.IsVisible);
            layer.Remove(existing);
        });
    }

    [WpfFact]
    public async Task HighlightClearsOnRecyclingReplacementCancellationReselectionAndDisconnect()
    {
        var a = new Border { Name = "Left", Width = 60, Height = 30, Background = Brushes.Red };
        var b = new Border { Name = "Right", Width = 60, Height = 30, Background = Brushes.Red };
        var panel = new StackPanel { Children = { a, b } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var layer = AdornerLayer.GetAdornerLayer(a);
            var ids = await AppearanceIds(client, targetId);
            async Task Check(string key, int duration, string expected, bool success = true)
            {
                var args = new { targetId, elementId = ids[key], duration };
                var report = await client.Tool("highlight_element", args, success);
                Assert.Equal(expected, report.GetProperty(success ? "status" : "code").GetString());
                if (success) Assert.Equal(duration, report.GetProperty("duration").GetInt32());
            }
            const int longDuration = 30000;
            await Check("Left", longDuration, "Added");
            Assert.Single(layer.GetAdorners(a)!);
            await Check("Right", 0, "Inactive");
            await Check("Right", -1, "InvalidDuration", false);
            await Check("Right", longDuration + 1, "InvalidDuration", false);
            Assert.Single(layer.GetAdorners(a)!);
            await Check("Right", longDuration, "Added");
            Assert.Null(layer.GetAdorners(a));
            Assert.Single(layer.GetAdorners(b)!);
            await Check("Right", 0, "Cleared");
            Assert.Null(layer.GetAdorners(b));
            await Check("Left", longDuration, "Added");
            a.DataContext = new object();
            Assert.Null(layer.GetAdorners(a));
            a.DataContext = null;
            await Check("Left", longDuration, "StaleElement", false);
            await Check("Right", longDuration, "Added");
            ids = await AppearanceIds(client, targetId);
            Assert.Null(layer.GetAdorners(b));
            await Check("Left", longDuration, "Added");
            a.Visibility = Visibility.Hidden;
            Assert.Null(layer.GetAdorners(a));
            await Check("Left", longDuration, "HighlightUnavailable", false);
            await Check("Right", longDuration, "Added");
            panel.Children.Remove(b);
            await Until(() => layer.GetAdorners(b) == null);
            a.Visibility = Visibility.Visible;
            panel.UpdateLayout();
            ids = await AppearanceIds(client, targetId);
            await Check("Left", longDuration, "Added");
            await client.Tool("disconnect", new { targetId });
            await Until(() => layer.GetAdorners(a) == null);
            await Check("Left", longDuration, "StaleTarget", false);
        });
    }
}
