namespace WpfDevTools.Inspector;

internal sealed record VisualTally(int? Total, string? Error = null)
{
    internal const int Limit = 12000;
}
