namespace WpfDevTools.Inspector;

internal sealed record WinUiStyleLayer(Guid Instance, string TargetType, bool IsSealed, int SetterCount);

internal sealed record WinUiStyles(string LocalState, WinUiStyleLayer[] Chain)
{
    internal const int MaxDepth = 32;

    internal bool Valid()
    {
        if (LocalState is "Null" or "Unset") return Chain is { Length: 0 };
        if (LocalState != "Style" || Chain is not { Length: > 0 and <= MaxDepth }) return false;
        var instances = new HashSet<Guid>();
        foreach (var row in Chain)
            if (row == null || row.Instance == Guid.Empty || !instances.Add(row.Instance) ||
                !WinUiMessage.ValidName(row.TargetType) || row.SetterCount < 0) return false;
        return true;
    }
}
