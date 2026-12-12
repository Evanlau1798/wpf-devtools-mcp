using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    public Task<CallToolResult> LayoutInfo(string targetId, string elementId, CancellationToken cancellationToken) =>
        Property(targetId, "layout", elementId, new(null), cancellationToken);

    public Task<CallToolResult> ClippingInfo(string targetId, string elementId, CancellationToken cancellationToken) =>
        Property(targetId, "clipping", elementId, new(null), cancellationToken);

    private static CallToolResult LayoutReport(string targetId, string? elementId, string method, PropertyResult result)
    {
        if (elementId == null || result is not { Error: null, Resources: null, Triggers: null, Styles: null,
                Template: null, Scope: null, Xaml: null, ViewModel: null, Scan: null, Source: null, Metadata: null })
            throw new InvalidDataException();

        if (method == "layout" && result is { Layout: { } l, Clipping: null })
        {
            if (l.DpiScaleX <= 0 || l.DpiScaleY <= 0 || l.CollapsedDistance is < 0 or >= 128 || (l.PathValid
                ? l.CollapsedDistance != null || !l.IsMeasureValid || !l.IsArrangeValid || l.ScreenOriginPixels == null || l.ToWindow == null ||
                    !Size(l.Actual) || !Size(l.Desired) || !Size(l.Render) || !Box(l.WindowBounds)
                : l is not { Actual: null, Desired: null, Render: null, ToWindow: null, WindowBounds: null,
                    ScreenOriginPixels: null })) throw new InvalidDataException();
            return Result(new
            {
                success = true, targetId, elementId, framework = "wpf", unit = "dip",
                l.IsMeasureValid, l.IsArrangeValid, l.PathValid, l.CollapsedDistance, l.IsVisible, l.DpiScaleX, l.DpiScaleY,
                l.Actual, l.Desired, l.Render, l.ToWindow, l.WindowBounds, l.ScreenOriginPixels
            });
        }

        if (method != "clipping" || result is not { Clipping: { } c, Layout: null } ||
            !Box(c.ClientBounds) || c.Clips.Count > 32 || c.Area < 0 ||
            (c.Area == 0 ? c.IntersectionBounds != null : !Box(c.IntersectionBounds)))
            throw new InvalidDataException();
        int last = -1;
        foreach (var clip in c.Clips)
        {
            if (clip is not { Type.Length: > 0 and <= 128, Distance: < 128,
                    Shape: "RectangleGeometry" or "EllipseGeometry" or "PathGeometry" or "StreamGeometry" } ||
                clip.Distance <= last || clip.Bounds != null && !Box(clip.Bounds)) throw new InvalidDataException();
            last = clip.Distance;
        }
        return Result(new
        {
            success = true, targetId, elementId, framework = "wpf", unit = "dip", space = "window",
            c.IsVisible, c.ClientBounds, c.Clips, c.IntersectionBounds, c.Area, empty = c.Area == 0,
            approximate = true, occlusion = "Unknown"
        });

        static bool Size(LayoutSize? value) => value is { Width: >= 0, Height: >= 0 };
        static bool Box(LayoutBox? value) => value is { Width: >= 0, Height: >= 0 };
    }
}
