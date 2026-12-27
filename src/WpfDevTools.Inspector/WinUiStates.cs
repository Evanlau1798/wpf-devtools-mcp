using System.Text.Json.Serialization;

namespace WpfDevTools.Inspector;

internal sealed record PublishedStates(long Generation, string Key, StateGroup[] Groups)
{
    internal const int MaxGroups = 16;
    internal const int MaxStates = 128;
    internal const int MaxTriggers = 256;
    internal const int MaxSetters = 256;

    internal bool Valid(WinUiMessage request)
    {
        if (Generation <= 0 || Generation != request.Generation || Key != request.RootKey ||
            !WinUiMessage.ValidKey(Key) || Groups is not { Length: > 0 and <= MaxGroups }) return false;
        int states = MaxStates, triggers = MaxTriggers, setters = MaxSetters;
        foreach (var group in Groups)
        {
            if (group?.States == null || group.Name != null && !WinUiMessage.ValidKey(group.Name) ||
                (states -= group.States.Length) < 0 ||
                group.Current is int i && (i < 0 || i >= group.States.Length)) return false;
            foreach (var state in group.States)
            {
                if (state?.Triggers == null || state.Name != null && !WinUiMessage.ValidKey(state.Name) ||
                    (triggers -= state.Triggers.Length) < 0) return false;
                if (state.AdaptiveTriggers is { } limits)
                {
                    if (limits.Length != state.Triggers.Length) return false;
                    for (int k = 0; k < limits.Length; k++)
                        if (limits[k] is { } limit && (state.Triggers[k] != null || !limit.Valid())) return false;
                }
                if (state.SetterPaths is { } paths && ((setters -= paths.Length) < 0 ||
                    paths.Any(path => path != null && !WinUiDefinition.Writable(path)))) return false;
            }
        }
        return true;
    }
}

internal sealed record StateGroup(string? Name, int? Current, StateItem[] States);
internal sealed record StateItem(string? Name, bool?[] Triggers,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string?[]? SetterPaths = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdaptiveLimit?[]? AdaptiveTriggers = null);

internal sealed record AdaptiveLimit(double? MinWindowWidth, double? MinWindowHeight)
{
    internal bool Valid() => Valid(MinWindowWidth) && Valid(MinWindowHeight);
    private static bool Valid(double? value) => value == null || value >= 0 && double.IsFinite(value.Value);
}
