namespace WpfDevTools.Inspector;

internal sealed record LayoutSize(double Width, double Height);
internal sealed record LayoutPoint(double X, double Y);
internal sealed record LayoutBox(double X, double Y, double Width, double Height);
internal sealed record LayoutMatrix(double M11, double M12, double M21, double M22, double OffsetX, double OffsetY);
