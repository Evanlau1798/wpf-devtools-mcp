using System.ComponentModel;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Mcp.Server.WinUI;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private readonly Dictionary<string, WinUiTarget> winUiChoices = new();
    private WinAppClient? winApp;
    private WinUiSdkClient? winSdk;
    private bool HasWinUi => winApp != null || winSdk != null;
    private static CallToolResult RequiresOfficial() =>
        Failure("Unsupported", "This operation requires a WinApp debug session.");
    private FieldPath? fieldPath;
    private string? fieldId;
    private (string Id, long Generation)? sdkElement;

    private async Task<CallToolResult> ConnectWinUi(string? choiceId, TargetScope scope, CancellationToken token)
    {
        candidates.Clear();
        WinUiTarget picked;
        if (choiceId != null)
        {
            if (!winUiChoices.TryGetValue(choiceId, out var prior) || Environment.TickCount64 - choicesIssued > 60_000)
                return Failure("StaleChoice", "Run connect with framework winui again.");
            if (!scope.Matches(prior.Endpoint)) return NotEnabled();
            var matches = WinUiTarget.Discover(e => e == prior.Endpoint);
            if (matches.Count != 1 || matches[0] != prior)
                return Failure("StaleChoice", "Run connect with framework winui again.");
            picked = prior;
        }
        else
        {
            winUiChoices.Clear();
            var available = WinUiTarget.Discover(scope.Matches);
            if (available.Count == 0 && scope.Specified) return NotEnabled();
            if (available.Count == 0)
                return Failure("NoWinUiWindow", "Open a WinUI SDK development window or use Start-WinUiDebugApp.ps1.");
            if (available.Count > 1)
            {
                choicesIssued = Environment.TickCount64;
                foreach (var candidate in available)
                    winUiChoices.Add(Guid.NewGuid().ToString("N"), candidate);
                return Result(new
                {
                    success = false, code = "AmbiguousTarget",
                    next = "Connect with framework winui and the known choiceId within one minute. Do not guess.",
                    choices = winUiChoices.Select(pair => new
                    {
                        choiceId = pair.Key, processId = pair.Value.Endpoint.Owner.Id,
                        windowHandle = pair.Value.Endpoint.Handle, pair.Value.Sources
                    })
                }, true);
            }
            picked = available[0];
        }

        winUiChoices.Clear();
        if (!scope.Matches(picked.Endpoint)) return NotEnabled();
        if (picked.Official != null)
            winApp = await WinAppClient.Connect(picked.File!, picked.Official, token);
        if (picked.Sdk != null)
        {
            try { winSdk = await WinUiSdkClient.Connect(picked.Sdk, token); }
            catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException)
            {
                Reset();
                return Failure("InvalidHandshake", "Check that the app and server use a compatible WinUI SDK.");
            }
            if (winApp != null) await winApp.ProbeSurface(token);
        }
        if (WinUiTarget.Discover(e => e == picked.Endpoint).SingleOrDefault() != picked)
            throw new WinUiFault("WinUiWindowChanged");

        address = Guid.NewGuid().ToString("N");
        string[] official = winApp == null ? [] :
            ["namedText", "visibility", "visibilitySource", "textBinding", "visualCount", "visualTree", "dpValueSource", "layoutInfo"];
        var sdk = new List<string>();
        if (winSdk != null)
        {
            sdk.Add("dispatcherPing");
            if (winSdk.CustomValidation) sdk.Add("customValidation");
            if (winSdk.VisualStates) sdk.Add("visualStates");
            if (winSdk.LayoutGeometry) sdk.AddRange(["layoutInfo", "clippingInfo"]);
            if (winSdk.DataInspection) sdk.AddRange(["bindings", "viewModel"]);
            if (winSdk.ModelCommands) sdk.AddRange(["modelCommands", "evaluateCommands"]);
            if (winSdk.CommandExecution) sdk.Add("executeCommand");
            if (winSdk.LayoutInvalidation) sdk.Add("invalidateLayout");
            if (winSdk.PropertyWatches) sdk.Add("watchDpChanges");
            if (winSdk.EventTracing) sdk.Add("traceRoutedEvents");
            if (winSdk.RenderStats) sdk.Add("renderStats");
            if (winSdk.BindingRetention) sdk.Add("bindingRetention");
            if (winSdk.Scrolling) sdk.Add("scrollToElement");
            if (winSdk.ContentTrees) sdk.Add("logicalTree");
            if (winSdk.NamedElements) sdk.AddRange(["namedElements", "highlightElement"]);
        }
        var providers = new List<object>();
        if (winApp != null) providers.Add(new { source = "winapp", version = "0.8.0", capabilities = official });
        if (winSdk != null) providers.Add(new { source = "sdk", version = "1", capabilities = sdk });
        return Result(new { success = true, targetId = address, mode = winApp == null ? "winui-sdk" : "winui-headless",
            capabilities = official.Concat(sdk).Distinct(), providers });
    }

    public Task<CallToolResult> SelectWinUi(string targetId, CancellationToken cancellationToken,
        string? name = null, string? automationId = null, string? validationKey = null, string? rootKey = null,
        string? sdkName = null) =>
        WinUiOperation(targetId, async token =>
    {
        if (stateRoot != null)
        {
            await winSdk!.ClearRoot(token);
            stateRoot = null;
        }
        if (sdkElement != null)
        {
            await winSdk!.ClearElement(token);
            sdkElement = null;
        }
        validationSelection = null;
        fieldId = null;
        fieldPath = null;
        winApp?.ClearTree();
        if (sdkName != null)
        {
            if (name != null || automationId != null || validationKey != null || rootKey != null ||
                !WpfDevTools.Inspector.WinUiMessage.ValidName(sdkName))
                return Failure("InvalidField", "Use sdkName alone with the exact name of one loaded element.");
            if (winSdk?.NamedElements != true)
                return Failure("Unsupported", "This window did not advertise namedElements in its SDK provider.");
            var result = await winSdk.SelectElement(sdkName, token);
            if (result.Error != null) return WinUiError(result.Error);
            string elementId = Guid.NewGuid().ToString("N");
            sdkElement = (elementId, result.Generation!.Value);
            return Result(new { success = true, targetId, elementId, source = "sdk" });
        }
        if (rootKey != null)
        {
            if (name != null || automationId != null || validationKey != null ||
                !WpfDevTools.Inspector.WinUiMessage.ValidKey(rootKey))
                return Failure("InvalidField", "Use only the registered WinUI state rootKey.");
            return await SelectStateRoot(targetId, rootKey, token);
        }
        if (validationKey != null)
        {
            if (name != null || automationId != null || !WpfDevTools.Inspector.WinUiMessage.ValidKey(validationKey))
                return Failure("InvalidField", "Use only the validationKey registered in the app.");
            return await SelectValidation(targetId, validationKey, token);
        }
        if (winApp == null) return RequiresOfficial();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
            string.IsNullOrWhiteSpace(automationId) || automationId.Length > 128)
            return Failure("InvalidField", "Supply an exact x:Name and AutomationId from the trusted project.");

        fieldPath = await winApp.Locate(name, automationId, token);
        await winApp.VerifyKey(fieldPath, token);
        fieldId = Guid.NewGuid().ToString("N");
        return Result(new { success = true, targetId, elementId = fieldId });
    }, cancellationToken, fromSdk: validationKey != null || rootKey != null || sdkName != null);

    public Task<CallToolResult> ReadWinUi(string targetId, string elementId, string field,
        CancellationToken cancellationToken) => WinUiOperation(targetId, async token =>
    {
        if (winApp == null) return RequiresOfficial();
        if (fieldPath == null || elementId != fieldId) return WinUiError("StaleElement");
        var value = await WinUiInspection.Read(winApp, fieldPath, field, token);
        return Result(new { success = true, targetId, elementId, field, value });
    }, cancellationToken);

    private Task<CallToolResult> WinUiOperation(string targetId, Func<CancellationToken, Task<CallToolResult>> operation,
        CancellationToken cancellation, bool fromSdk = false) => ExecuteAsync(token => targetId != address || !HasWinUi
            ? Task.FromResult(Stale()) : WithWinUiErrors(operation, token, fromSdk), TimeSpan.FromSeconds(20), cancellation);

    // A result from one provider cannot survive loss of the other selected provider.
    private async Task CheckCompanion(bool fromSdk, CancellationToken token)
    {
        if (winSdk == null || winApp == null) return;
        if (fromSdk)
        {
            await winApp.ProbeSurface(token);
            return;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try { await winSdk.Ping(deadline.Token); }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            throw new WinUiFault("StaleTarget");
        }
    }

    private async Task<CallToolResult> WithWinUiErrors(Func<CancellationToken, Task<CallToolResult>> operation,
        CancellationToken token, bool fromSdk = false, bool alreadyProbed = false)
    {
        try
        {
            if (!alreadyProbed) await CheckCompanion(fromSdk, token);
            var result = await operation(token);
            await CheckCompanion(fromSdk, token);
            return result;
        }
        catch (WinUiFault e)
        {
            if (e.Message is "StaleElement" or "FieldNotFound" or "AmbiguousField" or "UnsupportedField")
            {
                fieldPath = null;
                fieldId = null;
            }
            else if (e.Message is not ("InvalidField" or "FieldNotVisible" or "FieldTooLong" or "SourceUnavailable" or
                "UnsupportedProperty" or "TreeLimit"))
                Reset();
            return WinUiError(e.Message);
        }
        catch (IOException) when (fromSdk)
        {
            Reset();
            return Stale();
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
        "ConflictingSources" => "Check for duplicate providers on the same WinUI window. No source was chosen.",
        "FieldNotFound" or "StaleElement" => "Select the current instance again using the trusted source.",
        "AmbiguousField" or "AmbiguousElement" => "Use a unique x:Name. No candidate was selected.",
        "UnsupportedField" => "Use a static TextBlock under two supported containers.",
        "FieldNotVisible" => "Check regionVisibility, parentVisibility and visibility. Verify the record ID.",
        "InvalidField" => "Use text, textBinding, regionVisibility, parentVisibility or visibility. Append Source to a visibility field for its origin.",
        "UnsupportedProperty" => "Use Width or Visibility. For WinUI Button, try local Height or the Style and Template sources.",
        "SourceUnavailable" => "The effective source for this property could not be identified.",
        "FieldTooLong" => "The text exceeded the preview limit. No partial result is available.",
        "TreeLimit" => "The WinUI surface exceeds 12000 nodes. No total is available.",
        "WinAppMissing" or "WinAppVersion" => "Check the local official WinApp CLI 0.8.0 x64 installation.",
        _ => "Check the Debug window and WinApp installation. Reconnect before reading again."
    });
}
