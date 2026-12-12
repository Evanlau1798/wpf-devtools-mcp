namespace WpfDevTools.Mcp.Server.WinUI;

internal enum WinUiProjection { Visibility, VisibilitySource, Text, TextBinding, Key }

internal interface IWinUiProbe
{
    Task<FieldPath> Locate(string name, string automationId, CancellationToken token);
    Task VerifyKey(FieldPath path, CancellationToken token);
    Task<bool> IsOnScreen(string automationId, CancellationToken token);
    Task<string> Query(VisualNode node, string? parent, string? key, CancellationToken token,
        WinUiProjection projection = WinUiProjection.Visibility);
}

internal static class WinUiInspection
{
    internal static async Task<string> Read(IWinUiProbe app, FieldPath path, string field, CancellationToken token)
    {
        if (field is not ("text" or "textBinding"))
        {
            var (node, parent) = field switch
            {
                "regionVisibility" or "regionVisibilitySource" => (path.Region, null),
                "parentVisibility" or "parentVisibilitySource" => (path.Parent, path.Region.Handle),
                "visibility" or "visibilitySource" => (path.Field, path.Parent.Handle),
                _ => throw new WinUiFault("InvalidField")
            };
            var projection = field.EndsWith("Source", StringComparison.Ordinal)
                ? WinUiProjection.VisibilitySource : WinUiProjection.Visibility;
            await VerifyPath();
            await app.VerifyKey(path, token);
            var visibility = await app.Query(node, parent, null, token, projection);
            await VerifyPath();
            await app.VerifyKey(path, token);
            return visibility;
        }

        await VerifyPath();
        await app.VerifyKey(path, token);
        await RequireVisible();
        await CheckLayer(path.Region, null);
        await CheckLayer(path.Parent, path.Region.Handle);
        await CheckLayer(path.Field, path.Parent.Handle);
        await RequireVisible();
        var requested = field == "text" ? WinUiProjection.Text : WinUiProjection.TextBinding;
        var text = await app.Query(path.Field, path.Parent.Handle, path.AutomationId, token, requested);
        await VerifyPath();
        await RequireVisible();
        return text;

        async Task CheckLayer(VisualNode node, string? parent)
        {
            if (await app.Query(node, parent, node == path.Field ? path.AutomationId : null, token) != "Visible")
                throw new WinUiFault("FieldNotVisible");
            await VerifyPath();
        }

        async Task RequireVisible()
        {
            if (!await app.IsOnScreen(path.AutomationId, token)) throw new WinUiFault("FieldNotVisible");
        }

        async Task VerifyPath()
        {
            token.ThrowIfCancellationRequested();
            if (await app.Locate(path.Field.Name, path.AutomationId, token) != path)
                throw new WinUiFault("StaleElement");
        }
    }
}
