using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class CountingStack : StackPanel
    {
        internal int Measures, Arranges;
        internal double Requested = 125;
        protected override Size MeasureOverride(Size availableSize)
        {
            Measures++;
            return new(Requested, 25);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            Arranges++;
            return finalSize;
        }
    }

    [WpfTheory]
    [InlineData(1d)]
    [InlineData(0d)]
    public async Task LayoutInvalidationRequestsOneMeasureAndLetsTheDispatcherSettle(double opacity)
    {
        var panel = new CountingStack { HorizontalAlignment = HorizontalAlignment.Left, Opacity = opacity };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.True(panel.IsMeasureValid);
            Assert.Equal(125d, panel.ActualWidth);
            var start = (panel.Measures, panel.Arranges);
            panel.Requested = 166;
            var reply = await client.Tool("invalidate_layout", new { targetId, elementId });
            Assert.Equal("Requested", reply.GetProperty("status").GetString());
            await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var layout = await client.Tool("get_layout_info", new { targetId, elementId });
            Assert.True(panel.IsMeasureValid && panel.IsArrangeValid);
            Assert.Equal(166d, panel.ActualWidth);
            Assert.Equal(166d, layout.GetProperty("actual").GetProperty("width").GetDouble());
            Assert.Equal(start.Measures + 1, panel.Measures);
            Assert.Equal(start.Arranges + 1, panel.Arranges);
            await Task.Delay(110);
            Assert.Equal(start.Measures + 1, panel.Measures);
            var window = Window.GetWindow(panel)!;
            window.Content = new StackPanel();
            var stale = await client.Tool("invalidate_layout", new { targetId, elementId }, false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            Assert.Equal(start.Measures + 1, panel.Measures);
        });
    }
}
