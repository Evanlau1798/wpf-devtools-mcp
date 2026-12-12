using System.IO;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

// Intersect convex polygons in XamlRoot DIPs. Only the final result is
// reduced to an axis-aligned box. Mirrored transforms reverse the winding.
internal static class WinUiIntersection
{
    internal static (LayoutBox? Bounds, double Area) Calculate(PublishedGeometry geometry)
    {
        var size = geometry.RootSize;
        var points = Intersect(geometry.Corners,
            [new(0, 0), new(size.Width, 0), new(size.Width, size.Height), new(0, size.Height)]);
        foreach (var clip in geometry.Clips)
        {
            if (points.Count < 3) return (null, 0);
            points = Intersect(points, clip.Corners);
        }
        double area = Math.Abs(SignedArea(points));
        return area == 0 ? (null, 0) : (Bounds(points), area);
    }

    internal static LayoutBox Bounds(IReadOnlyList<LayoutPoint> points)
    {
        double left = points.Min(p => p.X), top = points.Min(p => p.Y);
        return new(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
    }

    private static double Side(LayoutPoint a, LayoutPoint b, LayoutPoint p) =>
        (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private static double SignedArea(IReadOnlyList<LayoutPoint> points)
    {
        double sum = 0;
        for (int i = 2; i < points.Count; i++)
            sum += Side(points[0], points[i - 1], points[i]);
        return sum / 2;
    }

    private static IReadOnlyList<LayoutPoint> Intersect(IReadOnlyList<LayoutPoint> points, LayoutPoint[] clip)
    {
        int winding = Math.Sign(SignedArea(clip));
        if (winding == 0) return [];
        for (int i = 0; i < clip.Length && points.Count >= 3; i++)
        {
            var start = clip[i];
            var end = clip[(i + 1) % clip.Length];
            var inside = new List<LayoutPoint>(points.Count + 1);
            var previous = points[^1];
            double from = winding * Side(start, end, previous);
            foreach (var next in points)
            {
                double to = winding * Side(start, end, next);
                if (from < 0 && to > 0 || from > 0 && to < 0)
                {
                    double fraction = from / (from - to);
                    inside.Add(new(previous.X + fraction * (next.X - previous.X),
                        previous.Y + fraction * (next.Y - previous.Y)));
                }
                if (to >= 0) inside.Add(next);
                previous = next;
                from = to;
            }
            // Each clipping half-plane can add at most one corner to a convex polygon.
            if (inside.Count > 8 + PublishedGeometry.MaxClips * 4) throw new InvalidDataException();
            points = inside;
        }
        return points;
    }
}
