namespace ContextChecks;

internal sealed partial class ScalarProbe
{
    internal int Reads, Adjacent;
    internal Action? Change;
    public int Total { get { Reads++; Change?.Invoke(); return 125; } }
    public int Other { get { Adjacent++; return 123; } }
}
