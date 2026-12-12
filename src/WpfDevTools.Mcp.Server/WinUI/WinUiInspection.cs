namespace WpfDevTools.Mcp.Server.WinUI;

internal interface IWinUiProbe
{
    Task<FieldPath> Locate(string name, string automationId, CancellationToken token);
    Task VerifyKey(FieldPath path, CancellationToken token);
    Task<bool> IsOnScreen(string automationId, CancellationToken token);
    Task<string> Query(VisualNode node, string? parent, string? key, CancellationToken token, bool includeText = false);
}

internal static class WinUiInspection
{
    internal static async Task<string> Read(IWinUiProbe app, FieldPath path, string field, CancellationToken token)
    {
        if (field is not ("regionVisibility" or "parentVisibility" or "visibility" or "text"))
            throw new WinUiFault("InvalidField");

        await VerifyPath();
        if (field != "text")
        {
            await app.VerifyKey(path, token);
            var visibility = field switch
            {
                "regionVisibility" => await app.Query(path.Region, null, null, token),
                "parentVisibility" => await app.Query(path.Parent, path.Region.Handle, null, token),
                _ => await app.Query(path.Field, path.Parent.Handle, null, token)
            };
            await VerifyPath();
            await app.VerifyKey(path, token);
            return visibility;
        }

        await app.VerifyKey(path, token);
        await RequireVisible();
        await CheckLayer(path.Region, null);
        await CheckLayer(path.Parent, path.Region.Handle);
        await CheckLayer(path.Field, path.Parent.Handle);
        await RequireVisible();
        var text = await app.Query(path.Field, path.Parent.Handle, path.AutomationId, token, includeText: true);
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
