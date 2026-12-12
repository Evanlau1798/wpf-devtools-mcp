using System.ComponentModel;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Mcp.Server.WinUI;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private readonly Dictionary<string, (string File, WinUiLease Entry)> winUiChoices = new();
    private WinAppClient? winApp;
    private FieldPath? fieldPath;
    private string? fieldId;

    private async Task<CallToolResult> ConnectWinUi(string? choiceId, TargetScope scope, CancellationToken token)
    {
        candidates.Clear();
        (string File, WinUiLease Entry) picked;
        if (choiceId != null)
        {
            if (!winUiChoices.TryGetValue(choiceId, out picked) || Environment.TickCount64 - choicesIssued > 60_000)
                return Failure("StaleChoice", "Run connect with framework winui again.");
        }
        else
        {
            winUiChoices.Clear();
            var available = WinUiLease.Discover().Where(x => scope.Matches(x.Value.Endpoint)).ToList();
            if (available.Count == 0 && scope.Specified) return NotEnabled();
            if (available.Count == 0)
                return Failure("NoWinUiWindow", "Start a trusted Debug project with Start-WinUiDebugApp.ps1.");
            if (available.Count > 1)
            {
                choicesIssued = Environment.TickCount64;
                foreach (var pair in available)
                    winUiChoices.Add(Guid.NewGuid().ToString("N"), (pair.Key, pair.Value));
                return Result(new
                {
                    success = false, code = "AmbiguousTarget",
                    next = "Connect with framework winui and the known choiceId within one minute. Do not guess.",
                    choices = winUiChoices.Select(pair => new
                    {
                        choiceId = pair.Key, processId = pair.Value.Entry.Id, windowHandle = pair.Value.Entry.Window
                    })
                }, true);
            }
            picked = (available.Single().Key, available.Single().Value);
        }

        winUiChoices.Clear();
        if (!scope.Matches(picked.Entry.Endpoint)) return NotEnabled();
        winApp = await WinAppClient.Connect(picked.File, picked.Entry, token);
        address = Guid.NewGuid().ToString("N");
        return Result(new { success = true, targetId = address, mode = "winui-headless",
            capabilities = new[] { "namedText", "visibility", "visibilitySource", "textBinding", "visualCount", "visualTree" } });
    }

    public Task<CallToolResult> SelectWinUi(string targetId, string name, string automationId,
        CancellationToken cancellationToken) => WinUiOperation(async token =>
    {
        if (winApp == null || targetId != address) return Stale();
        fieldId = null;
        fieldPath = null;
        winApp.ClearTree();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
            string.IsNullOrWhiteSpace(automationId) || automationId.Length > 128)
            return Failure("InvalidField", "Supply an exact x:Name and AutomationId from the trusted project.");

        fieldPath = await winApp.Locate(name, automationId, token);
        await winApp.VerifyKey(fieldPath, token);
        fieldId = Guid.NewGuid().ToString("N");
        return Result(new { success = true, targetId, elementId = fieldId });
    }, cancellationToken);

    public Task<CallToolResult> ReadWinUi(string targetId, string elementId, string field,
        CancellationToken cancellationToken) => WinUiOperation(async token =>
    {
        if (winApp == null || targetId != address) return Stale();
        if (fieldPath == null || elementId != fieldId) return WinUiError("StaleElement");
        var value = await WinUiInspection.Read(winApp, fieldPath, field, token);
        return Result(new { success = true, targetId, elementId, field, value });
    }, cancellationToken);

    private Task<CallToolResult> WinUiOperation(Func<CancellationToken, Task<CallToolResult>> operation,
        CancellationToken cancellation) => ExecuteAsync(token => WithWinUiErrors(operation, token),
            TimeSpan.FromSeconds(20), cancellation);

    private async Task<CallToolResult> WithWinUiErrors(Func<CancellationToken, Task<CallToolResult>> operation,
        CancellationToken token)
    {
        try { return await operation(token); }
        catch (WinUiFault e)
        {
            if (e.Message is "StaleElement" or "FieldNotFound" or "AmbiguousField" or "UnsupportedField")
            {
                fieldPath = null;
                fieldId = null;
            }
            else if (e.Message is not ("InvalidField" or "FieldNotVisible" or "FieldTooLong" or "SourceUnavailable" or "TreeLimit"))
                Reset();
            return WinUiError(e.Message);
        }
        catch (Exception e) when (WinAppWire.Malformed(e) || e is IOException or Win32Exception or
            ArgumentException or UnauthorizedAccessException)
        {
            Reset();
            return WinUiError("InvalidWinUiReply");
        }
    }

    private static CallToolResult WinUiError(string code) => Failure(code, code switch
    {
        "FieldNotFound" or "StaleElement" => "Select the current instance again using the trusted source.",
        "AmbiguousField" => "Use a unique x:Name. No candidate was selected.",
        "UnsupportedField" => "Use a static TextBlock under two supported containers.",
        "FieldNotVisible" => "Check regionVisibility, parentVisibility and visibility. Verify the record ID.",
        "InvalidField" => "Use text, textBinding, regionVisibility, parentVisibility or visibility. Append Source to a visibility field for its origin.",
        "SourceUnavailable" => "The effective source could not be identified. Read the visibility value separately.",
        "FieldTooLong" => "The text exceeded the preview limit. No partial result is available.",
        "TreeLimit" => "The WinUI surface exceeds 12000 nodes. No total is available.",
        "WinAppMissing" or "WinAppVersion" => "Check the local official WinApp CLI 0.8.0 x64 installation.",
        _ => "Check the Debug window and WinApp installation. Reconnect before reading again."
    });
}
