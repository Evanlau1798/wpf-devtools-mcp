using ModelContextProtocol.Protocol;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private sealed record StateRootSelection(string Id, string Key, long Generation);
    private StateRootSelection? stateRoot;

    private static CallToolResult RequiresStates() =>
        Failure("Unsupported", "Visual state groups require a registered WinUI SDK root with visualStates.");

    private async Task<CallToolResult> SelectStateRoot(string targetId, string key, CancellationToken token)
    {
        if (winSdk?.VisualStates != true) return RequiresStates();
        var result = await winSdk.SelectRoot(key, token);
        if (result.Error != null) return WinUiError(result.Error);
        string elementId = Guid.NewGuid().ToString("N");
        stateRoot = new(elementId, key, result.Generation!.Value);
        return Result(new { success = true, targetId, elementId, source = "sdk" });
    }

    private async Task<CallToolResult> ReadStateGroups(string targetId, string? elementId, CancellationToken token)
    {
        if (stateRoot is not { } root || root.Id != elementId) return WinUiError("StaleElement");
        var result = await winSdk!.States(root.Key, root.Generation, token);
        if (result.Error == "StateLimit")
            return Failure(result.Error, "The registered WinUI root exceeds the group, state, trigger or setter limit.");
        if (result.Error == "StatesUnavailable")
            return Failure(result.Error, "Select a registered root with verifiable visual state groups.");
        if (result.Error != null)
        {
            stateRoot = null;
            return WinUiError(result.Error);
        }
        return Result(new
        {
            success = true, targetId, elementId, framework = "winui", source = "sdk",
            groups = result.StateGroups!.Groups.Select(group => new
            {
                group.Name, group.Current,
                states = group.States.Select(state => new
                {
                    state.Name, state.Triggers, state.AdaptiveTriggers,
                    setterCount = state.SetterPaths?.Length, state.SetterPaths
                })
            }),
            result.StateGroups.Generation, coverage = "visualStateGroups"
        });
    }
}
