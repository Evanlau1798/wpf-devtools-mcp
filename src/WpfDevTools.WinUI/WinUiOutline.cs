using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Preview = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview;

namespace WpfDevTools.WinUI;

// Only touch an empty hand-in slot. The app can replace its contents at any time.
internal sealed class WinUiOutline(FrameworkElement element)
{
    private ContainerVisual? owned;
    private DispatcherQueueTimer? timer;

    internal bool Clear()
    {
        timer?.Stop();
        timer = null;
        var previous = owned;
        owned = null;
        if (previous == null || !ReferenceEquals(Preview.GetElementChildVisual(element), previous))
            return false;
        Preview.SetElementChildVisual(element, null);
        return true;
    }

    internal bool Add(int duration)
    {
        Clear();
        if (!(element.ActualWidth >= 8 && element.ActualHeight >= 8) ||
            Preview.GetElementChildVisual(element) != null) return false;

        var compositor = Preview.GetElementVisual(element).Compositor;
        var frame = compositor.CreateContainerVisual();
        frame.IsHitTestVisible = false;
        frame.RelativeSizeAdjustment = Vector2.One;
        Draw(frame, 0, 4, Microsoft.UI.Colors.Black);
        Draw(frame, 1, 2, Microsoft.UI.Colors.White);

        var expiry = element.DispatcherQueue.CreateTimer();
        expiry.IsRepeating = false;
        expiry.Interval = TimeSpan.FromMilliseconds(duration);
        expiry.Tick += (sender, _) =>
        {
            if (ReferenceEquals(timer, sender)) Clear();
        };
        if (Preview.GetElementChildVisual(element) != null) return false;
        timer = expiry;
        owned = frame;
        try
        {
            Preview.SetElementChildVisual(element, frame);
            if (!ReferenceEquals(Preview.GetElementChildVisual(element), frame))
            {
                Clear();
                return false;
            }
            expiry.Start();
            return true;
        }
        catch
        {
            Clear();
            throw;
        }
    }

    private static void Draw(ContainerVisual frame, float inset, float thickness, Windows.UI.Color color)
    {
        var compositor = frame.Compositor;
        var brush = compositor.CreateColorBrush(color);
        // Relative sizes and offsets keep all four edges inside the transformed element.
        for (int edge = 0; edge < 4; edge++)
        {
            bool horizontal = edge < 2, bottom = edge == 1, right = edge == 3;
            var line = compositor.CreateSpriteVisual();
            line.IsHitTestVisible = false;
            line.Brush = brush;
            line.RelativeSizeAdjustment = horizontal ? Vector2.UnitX : Vector2.UnitY;
            line.Size = horizontal ? new(-2 * inset, thickness) : new(thickness, -2 * inset);
            line.RelativeOffsetAdjustment = new(right ? 1 : 0, bottom ? 1 : 0, 0);
            line.Offset = new(right ? -thickness - inset : inset, bottom ? -thickness - inset : inset, 0);
            frame.Children.InsertAtTop(line);
        }
    }
}
