using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class Caption
    {
        public int Reads;
        public string Value { get { Reads++; return "Sample"; } }
    }

    private sealed class Surface : Border
    {
        public int Measures, Arranges, Paints, Reads;
        public new Brush Background { get { Reads++; return base.Background; } set => base.Background = value; }
        protected override Size MeasureOverride(Size size) { Measures++; return base.MeasureOverride(size); }
        protected override Size ArrangeOverride(Size size) { Arranges++; return base.ArrangeOverride(size); }
        protected override void OnRender(DrawingContext drawing) { Paints++; base.OnRender(drawing); }
    }

    private static async Task<(JsonElement Metadata, BitmapSource Image)> ReadPng(Client client, string targetId, string elementId)
    {
        var result = await client.Invoke("tools/call", new { name = "element_screenshot", arguments = new { targetId, elementId } });
        Assert.True(result.TryGetProperty("structuredContent", out var meta), "Missing image metadata");
        Assert.True(meta.GetProperty("success").GetBoolean(), meta.GetRawText());
        Assert.Equal("elementOffscreen", meta.GetProperty("captureKind").GetString());
        Assert.Equal(targetId, meta.GetProperty("targetId").GetString());
        Assert.Equal(elementId, meta.GetProperty("elementId").GetString());
        Assert.Equal("unknown", meta.GetProperty("occlusion").GetString());
        var blocks = result.GetProperty("content");
        Assert.Equal(2, blocks.GetArrayLength());
        Assert.DoesNotContain("iVBOR", meta.GetRawText());
        Assert.Equal("image", blocks[1].GetProperty("type").GetString());
        Assert.Equal("image/png", blocks[1].GetProperty("mimeType").GetString());
        using var stream = new MemoryStream(blocks[1].GetProperty("data").GetBytesFromBase64());
        var frame = Assert.Single(new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames);
        Assert.Equal(frame.PixelWidth, meta.GetProperty("pixelWidth").GetInt32());
        Assert.Equal(frame.PixelHeight, meta.GetProperty("pixelHeight").GetInt32());
        return (meta, new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0));
    }

    private static async Task RejectImage(Client client, string targetId, string elementId, string code = "CaptureUnavailable")
    {
        var result = await client.Invoke("tools/call", new { name = "element_screenshot", arguments = new { targetId, elementId } });
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal(code, result.GetProperty("structuredContent").GetProperty("code").GetString());
        Assert.Equal("text", Assert.Single(result.GetProperty("content").EnumerateArray()).GetProperty("type").GetString());
        Assert.DoesNotContain("iVBOR", result.GetRawText());
    }

    [WpfFact]
    public async Task ScreenshotUsesLocalPixelsWithClipAndRotationWithoutReadingBindingsOrSiblings()
    {
        var caption = new Caption();
        var text = new TextBlock { Margin = new Thickness(12, 12, 0, 0) };
        text.SetBinding(TextBlock.TextProperty, new Binding("Value") { Source = caption });
        var target = new Surface
        {
            Name = "Left", Background = Brushes.Teal, Child = text, Width = 80, Height = 48,
            Clip = new RectangleGeometry(new Rect(6, 4, 64, 40)), RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new RotateTransform(13), Margin = new Thickness(10)
        };
        var cover = new Border { Background = Brushes.Magenta };
        target.Resources["Unused"] = new VisualBrush { AutoLayoutContent = false, Visual = cover };
        var grid = new Grid { Children = { target, cover } };
        await WithPropertyTarget(new StackPanel { Children = { grid } }, async (client, targetId, _) =>
        {
            string id = (await AppearanceIds(client, targetId))["Left"];
            var dpi = VisualTreeHelper.GetDpi(target);
            var before = (target.Measures, target.Arranges, target.Paints, target.Reads, caption.Reads);
            var (meta, image) = await ReadPng(client, targetId, id);
            Assert.Equal(before, (target.Measures, target.Arranges, target.Paints, target.Reads, caption.Reads));
            Assert.Equal(dpi.DpiScaleX, meta.GetProperty("dpiScaleX").GetDouble());
            Assert.Equal(dpi.DpiScaleY, meta.GetProperty("dpiScaleY").GetDouble());
            Assert.Equal(Math.Ceiling(80 * dpi.DpiScaleX), image.PixelWidth);
            Assert.Equal(Math.Ceiling(48 * dpi.DpiScaleY), image.PixelHeight);
            var pixels = new uint[image.PixelWidth * image.PixelHeight];
            image.CopyPixels(pixels, 4 * image.PixelWidth, 0);
            Assert.Equal(0u, pixels[0]);
            Assert.Contains(0xff008080u, pixels);
            Assert.DoesNotContain(0xffff00ffu, pixels);
            target.DataContext = new object();
            await RejectImage(client, targetId, id, "StaleElement");
        });
    }

    [WpfFact]
    public async Task ScreenshotRejectsOutsideBrushAndProtectedOrHiddenContentWithoutReturningPixels()
    {
        var target = new Border { Name = "Left", Background = Brushes.Teal, Width = 80, Height = 40 };
        var sibling = new Border { Name = "Right", Background = Brushes.Red, Width = 20, Height = 20 };
        var panel = new StackPanel { Children = { target, sibling } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            string id = (await AppearanceIds(client, targetId))["Left"];
            var brush = new VisualBrush { AutoLayoutContent = false, Visual = sibling };
            target.Background = brush;
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.Background = new DrawingBrush(new GeometryDrawing(brush, null, new RectangleGeometry(new Rect(0, 0, 5, 5))));
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.Background = Brushes.Teal;
            target.OpacityMask = brush;
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.OpacityMask = null;
            target.Child = new PasswordBox();
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.Child = new TextBox();
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.Child = null;
            panel.Clip = new RectangleGeometry(new Rect(0, 0, 2, 2));
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            panel.Clip = null;
            target.Visibility = Visibility.Hidden;
            panel.UpdateLayout();
            await RejectImage(client, targetId, id);
            target.Visibility = Visibility.Visible;
            panel.UpdateLayout();
            await ReadPng(client, targetId, id);
            await client.Tool("disconnect", new { targetId });
            await RejectImage(client, targetId, id, "StaleTarget");
        });
    }

    private sealed class TrackingBorder : Border
    {
        internal int Calls;
        protected override int VisualChildrenCount { get { Calls++; return base.VisualChildrenCount; } }
        protected override Visual GetVisualChild(int index) { Calls++; return base.GetVisualChild(index); }
    }

    [WpfFact]
    public async Task ScreenshotRejectsUnverifiedVisualChildrenBeforeWalkingThemAndDoesNotTransferBetweenTargets()
    {
        var branch = new TrackingBorder { Width = 90, Height = 40, Child = new Border { Background = Brushes.Red } };
        var target = new Border { Name = "Left", Child = branch };
        var panel = new StackPanel { Children = { target } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var id = (await AppearanceIds(client, targetId))["Left"];
            var count = branch.Calls;
            await RejectImage(client, targetId, id);
            Assert.Equal(count, branch.Calls);
            await RejectImage(client, targetId, "bad", "InvalidElement");
            await RejectImage(client, Guid.NewGuid().ToString("N"), id, "StaleTarget");
            var wrong = await client.Tool("element_screenshot", new { targetId, elementId = id, processId = 1 }, false);
            Assert.Equal("UnknownArgument", wrong.GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public void ScreenshotChecksTheActualRecordedResourcesIncludingClocksAndNestedBrushes()
    {
        var alias = new VisualBrush { AutoLayoutContent = false, Visual = new Border() };
        var shape = new Rect(0, 0, 20, 10);
        var drawing = new GeometryDrawing(alias, null, new RectangleGeometry(shape));
        var time = new System.Windows.Media.Animation.DoubleAnimation(1, .2, TimeSpan.FromSeconds(1)).CreateClock();
        bool Allowed(Action<DrawingContext> action)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) action(dc);
            int resources = 20;
            return RecordedDrawing.CanRender(v, ref resources, default);
        }
        Assert.True(Allowed(dc => dc.DrawRectangle(Brushes.Red, null, shape)));
        Assert.False(Allowed(dc => dc.DrawRectangle(null, new Pen(alias, 1), shape)));
        Assert.False(Allowed(dc => dc.DrawImage(new DrawingImage(drawing), shape)));
        Assert.False(Allowed(dc => dc.DrawRectangle(new BitmapCacheBrush
        {
            AutoLayoutContent = false, Target = new Border()
        }, null, shape)));
        Assert.False(Allowed(dc =>
        {
            dc.PushOpacity(1, time);
            dc.DrawRectangle(Brushes.Red, null, shape);
            dc.Pop();
        }));
    }

    [WpfFact]
    public async Task ScreenshotHonorsCancellationAndLeavesNoBrushAttachedToTheElement()
    {
        var window = CreateWindow();
        try
        {
            var button = new Button { Name = "Save", Width = 80, Height = 32, Content = "Test" };
            window.Content = button;
            window.UpdateLayout();
            await Until(() => button.IsLoaded && button.IsArrangeValid);
            var scope = new WindowInspection(window);
            string id = Assert.Single(scope.Summarize().Elements).ElementId;
            Assert.Throws<OperationCanceledException>(() => scope.Capture(id, new CancellationToken(true)));
            for (int i = 0; i < 3; i++)
            {
                var shot = scope.Capture(id, default);
                Assert.Null(shot.Error);
                Assert.NotNull(shot.Png);
            }
            var weak = new WeakReference(button);
            window.Content = null;
            button = null!;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            for (int i = 0; i < 5 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            Assert.False(weak.IsAlive);
            GC.KeepAlive(scope);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task ScreenshotBudgetCannotBeUsedForNormalRequestsOrReplies()
    {
        using var stream = new MemoryStream();
        var large = new byte[128 * 1024 + 1];
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeFrame.WriteAsync(stream, large, default));
        Assert.Equal(0, stream.Length);
        stream.Write(BitConverter.GetBytes(large.Length));
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => InspectionProtocol.ReadAsync<InspectionRequest>(stream, default));
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => InspectionProtocol.ReadAsync<InspectionResponse>(stream, default));
    }

    [WpfFact]
    public async Task ScreenshotLargePngUsesOnlyTheImageResponseBudgetAndKeepsTheConnection()
    {
        var bytes = new byte[256 * 256 * 4];
        new Random(234).NextBytes(bytes);
        for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        var rgb = BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgra32, null, bytes, 1024);
        rgb.Freeze();
        var image = new Image { Name = "Left", Source = rgb, Width = 256, Height = 256 };
        var panel = new StackPanel { Children = { image } };
        await WithPropertyTarget(panel, async (client, targetId, _) =>
        {
            var window = Window.GetWindow(panel);
            window.Width = window.Height = 400;
            window.UpdateLayout();
            var id = (await AppearanceIds(client, targetId))["Left"];
            var (_, result) = await ReadPng(client, targetId, id);
            if (result.PixelWidth == 256)
            {
                var pixels = new byte[bytes.Length];
                result.CopyPixels(pixels, 1024, 0);
                Assert.True(bytes.AsSpan().SequenceEqual(pixels));
            }
            // Uniform stretch is constrained by Height even with an oversized Width.
            image.Width = 8000;
            window.UpdateLayout();
            Assert.Equal(256, image.RenderSize.Width);
            image.Stretch = Stretch.Fill;
            window.UpdateLayout();
            Assert.Equal(8000, image.RenderSize.Width);
            await RejectImage(client, targetId, id, "CaptureLimit");
            await client.Tool("ping", new { targetId });
        });
    }
}
