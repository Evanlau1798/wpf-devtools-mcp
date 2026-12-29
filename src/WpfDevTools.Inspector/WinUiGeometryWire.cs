namespace WpfDevTools.Inspector;

internal sealed record PublishedClip(int Distance, string Kind, LayoutPoint[] Corners);

internal sealed record PublishedGeometry(long Generation, LayoutSize Actual, LayoutSize Desired,
    LayoutSize Render, double Scale, LayoutSize RootSize, LayoutPoint? ParentOrigin,
    LayoutPoint[] Corners, PublishedClip[] Clips)
{
    internal const int MaxClips = 32;

    internal bool Valid(long? generation)
    {
        if (Generation <= 0 || Generation != generation || !Size(Actual) || !Size(Desired) || !Size(Render) ||
            !Size(RootSize) || Scale is not (> 0 and <= 100) || ParentOrigin != null && !Point(ParentOrigin) ||
            !Quad(Corners) || Clips.Length > MaxClips) return false;
        int last = -1;
        foreach (var clip in Clips)
        {
            if (clip == null || clip.Distance <= last || clip.Distance >= 128 ||
                clip.Kind is not ("Element" or "ScrollContentPresenter") || !Quad(clip.Corners)) return false;
            last = clip.Distance;
        }
        return true;
    }

    private static bool Size(LayoutSize value) => value is
        { Width: >= 0 and <= 10_000_000, Height: >= 0 and <= 10_000_000 };

    private static bool Point(LayoutPoint value) => value != null &&
        Math.Abs(value.X) <= 10_000_000 && Math.Abs(value.Y) <= 10_000_000;

    // A two-dimensional affine transform of a rectangle preserves its diagonals' midpoint.
    // XAML returns single-precision coordinates, including for rotated corners.
    private static bool Quad(LayoutPoint[] points)
    {
        if (points.Length != 4 || !points.All(Point)) return false;
        var tolerance = 0.001 + points.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))) * 0.0000005;
        return Math.Abs((points[0].X + points[2].X) - (points[1].X + points[3].X)) <= tolerance &&
            Math.Abs((points[0].Y + points[2].Y) - (points[1].Y + points[3].Y)) <= tolerance;
    }
}
