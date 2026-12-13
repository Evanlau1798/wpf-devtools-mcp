using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ContextChecks;

internal sealed partial class LayoutCounter : Panel
{
    private int measures, arranges;
    private double requested = 125;

    protected override Size MeasureOverride(Size availableSize)
    {
        measures++;
        return new(requested, 25);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        arranges++;
        return finalSize;
    }

    internal static async Task Verify(StackPanel parent, Client client)
    {
        var panel = new LayoutCounter { Name = "MeasureTarget", HorizontalAlignment = HorizontalAlignment.Left };
        parent.Children.Insert(0, panel);
        try
        {
            await Task.Delay(260);
            string id = await client.Select("sdkName", panel.Name);
            if (panel.ActualWidth != 125) throw new InvalidOperationException("Unexpected initial width.");
            var first = (panel.measures, panel.arranges);
            panel.requested = 166;
            var result = await client.Read("invalidate_layout", id);
            if (result.GetProperty("status").GetString() != "Requested")
                throw new InvalidOperationException("Layout invalidation not requested.");
            await Task.Delay(270);
            var layout = await client.Read("get_layout_info", id);
            if (panel.ActualWidth != 166 || layout.GetProperty("actual").GetProperty("width").GetDouble() != 166 ||
                panel.measures != first.measures + 1 || panel.arranges != first.arranges + 1)
                throw new InvalidOperationException("Unexpected measure, arrange or size.");
            await Task.Delay(210);
            if (panel.measures != first.measures + 1) throw new InvalidOperationException("Repeated invalidation.");
            panel.DataContext = new object();
            await client.Read("invalidate_layout", id, stale: true);
        }
        finally { parent.Children.Remove(panel); }
    }
}
