using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly SemaphoreSlim foreground = new(1, 1);
    private readonly SemaphoreSlim gate = new(1, 1);
    private NamedPipeClientStream? pipe;
    private WindowEndpoint? selected;
    private Guid grant;
    private string? address;
    private long sequence;
    internal bool IsLocalHttp { get; init; }
    private bool wpf8;
    private bool wpf48;
    private bool wpf48Buttons;
    private bool wpf48ButtonCount;
    private bool wpf48LocalBindings;
    private bool catalogBindings;
    private bool catalogProperties;
    private bool passiveSummaries;
    private sealed class UnsupportedProfileMethod : Exception;

    private readonly Dictionary<string, (WindowEndpoint Window, Guid? Registration)> candidates = new(StringComparer.Ordinal);
    private long choicesIssued;

    public Task<CallToolResult> Connect(CancellationToken cancellationToken, string? choiceId = null,
        string framework = "wpf", int? processId = null, long? windowHandle = null) =>
        ExecuteAsync(async token =>
        {
            if (pipe != null || HasWinUi)
                return Failure("AlreadyConnected", "Disconnect the current target before selecting another.");
            if (processId is <= 0 || windowHandle is <= 0)
                return Failure("InvalidTarget", "Use positive identifiers from the known debug launch.");
            var scope = new TargetScope(processId, windowHandle);
            if (framework == "winui")
                return await WithWinUiErrors(t => ConnectWinUi(choiceId, scope, t), token);
            if (framework != "wpf") return Failure("InvalidFramework", "Use wpf or winui.");
            winUiChoices.Clear();
            Guid? registration = null;
            if (choiceId != null)
            {
                if (!candidates.TryGetValue(choiceId, out var prior) ||
                    Environment.TickCount64 - choicesIssued > 60_000 || !prior.Window.IsCurrent() ||
                    prior.Registration == null || prior.Registration != prior.Window.Registration())
                    return StaleWpfChoice();
                selected = prior.Window;
                registration = prior.Registration;
            }
            else
            {
                candidates.Clear();
                var choices = WindowEndpoint.Discover().Where(scope.Matches).ToList();
                if (choices.Count == 0 && scope.Specified) return NotEnabled();
                if (choices.Count == 0)
                    return Failure("NoDebugWindow", "Open a WPF window with its debug host enabled.");
                if (choices.Count > 1)
                {
                    choicesIssued = Environment.TickCount64;
                    foreach (var window in choices)
                        candidates.Add(Guid.NewGuid().ToString("N"), (window, window.Registration()));
                    return Result(new
                    {
                        success = false,
                        code = "AmbiguousTarget",
                        next = "Use connect(choiceId) within one minute. Older hosts require the known processId and windowHandle. Do not guess.",
                        choices = candidates.Select(pair => new
                        {
                            choiceId = pair.Key, processId = pair.Value.Window.Owner.Id, windowHandle = pair.Value.Window.Handle
                        })
                    }, true);
                }
                selected = choices[0];
            }

            candidates.Clear();
            if (!scope.Matches(selected)) return NotEnabled();
            pipe = await selected.ConnectAsync(token);
            sequence = 1;
            await InspectionProtocol.WriteAsync(pipe, new InspectionRequest(1, "connect", Guid.Empty, null), token);
            var reply = await InspectionProtocol.ReadAsync<InspectionResponse>(pipe, token);
            bool limited = reply.Mode is InspectionProtocol.Wpf8Mode or InspectionProtocol.Wpf8LaunchMode
                or InspectionProtocol.Wpf8AttachMode;
            bool legacy = reply.Mode == "wpf-sdk-net48";
            if (reply.Id != 1 || reply.Error != null || reply.TargetId == Guid.Empty ||
                reply.ButtonBinding != null || reply.Caption != null || reply.WindowTitles == false ||
                !legacy && (reply.NamedButtons != null || reply.ButtonVisualCount != null || reply.ButtonLocalBindings != null) ||
                legacy && reply != new InspectionResponse(1, reply.TargetId, Mode: "wpf-sdk-net48",
                    NamedButtons: reply.NamedButtons == true ? true : null,
                    ButtonLocalBindings: reply.NamedButtons == true && reply.ButtonLocalBindings == true ? true : null,
                    ButtonVisualCount: reply.NamedButtons == true && reply.ButtonVisualCount == true ? true : null) ||
                !limited && !legacy && reply.Mode is not ("wpf-sdk" or "wpf-launch" or "wpf-attach") ||
                limited && reply != InspectionProtocol.Wpf8Hello(reply.TargetId,
                    reply.Mode == InspectionProtocol.Wpf8LaunchMode, reply.ReusedExistingHost,
                    reply.CatalogBindings == true, reply.BooleanWatches == true, reply.CatalogProperties == true,
                    reply.PassiveSummaries == true, reply.WindowTitles == true, reply.PassiveEvents == true) ||
                !limited && (reply.CatalogBindings != null || reply.CatalogProperties != null ||
                    reply.PassiveSummaries != null || reply.PassiveEvents != null) ||
                (reply.Mode is "wpf-attach" or InspectionProtocol.Wpf8AttachMode) != selected.SelectedServer.HasValue ||
                selected.SelectedServer.HasValue != reply.ReusedExistingHost.HasValue ||
                reply.Summary != null || reply.Observation != null || reply.Binding != null || reply.Number != null ||
                reply.Runtime != null || reply.Visuals != null || reply.Tree != null || reply.Property != null || reply.Highlight != null ||
                reply.Image != null || reply.Command != null || reply.Reading != null || reply.Edited != null ||
                reply.Updated != null || reply.Changed != null ||
                reply.Invalidation != null || reply.LayoutInvalidation == false ||
                reply.BindingStatuses != null || reply.BindingStatusWatches == false ||
                reply.BindingPartWatches != null && (reply.BindingPartWatches != true || reply.BindingStatusWatches != true) ||
                reply.Route != null || reply.History != null || reply.PropertyWatches == false ||
                reply.BooleanWatches != null && (reply.BooleanWatches != true || reply.PropertyWatches != true) ||
                reply.Events != null || reply.RoutedEvents == false ||
                reply.Frames != null || reply.RenderStats == false ||
                reply.Retention != null || reply.BindingRetention == false ||
                reply.BindingRows != null && (reply.BindingRows != true || reply.BindingRetention != true) ||
                reply.Scroll != null || reply.Scrolling == false ||
                reply.NestedScrolling != null && (reply.NestedScrolling != true || reply.Scrolling != true) ||
                reply.ResourceReports != null && (reply.ResourceReports != true || reply.Mode != "wpf-sdk") ||
                reply.ModelCommands == false ||
                reply.DecimalCommandParameter != null && (reply.DecimalCommandParameter != true || reply.ModelCommands != true) ||
                reply.CommandExecution != null && (reply.CommandExecution != true || reply.ModelCommands != true) ||
                !selected.IsCurrent())
            {
                Reset();
                return reply.Error == "Denied"
                    ? Failure("Denied", "Check that the debug window is visible and uses this server installation.")
                    : Failure("InvalidHandshake", "Check the installed debug host version.");
            }

            // The local HTTP tool set cannot count visuals. Never grant an unusable CLR4 target.
            if (legacy && IsLocalHttp)
            {
                Reset();
                return Failure("Unsupported", "Use this server over STDIO for a .NET Framework SDK window.");
            }

            // A listener can be replaced between discovery and the handshake without changing the HWND.
            if (registration.HasValue && registration != selected.Registration())
            {
                Reset();
                return StaleWpfChoice();
            }
            grant = reply.TargetId;
            address = Guid.NewGuid().ToString("N");
            wpf8 = limited;
            wpf48 = legacy;
            wpf48Buttons = reply.NamedButtons == true;
            string[] capabilities = wpf48Buttons ? ["namedButtons", "isEnabled", "visualCount"] :
                wpf48 ? ["visualCount"] : wpf8 ? ["namedButtons", "isEnabled", "visualCount", "visualTree", "logicalTree"] :
                ["namedButtons", "isEnabled", "boundText", "commands", "visualCount", "visualTree",
                "bindings", "dpValueSource", "dpMetadata", "validationErrors", "viewModel", "logicalTree", "nameScope",
                "xaml", "appliedStyles", "templateTree", "triggers", "resourceChain", "layoutInfo", "clippingInfo",
                "highlightElement", "elementScreenshot"];
            wpf48LocalBindings = reply.ButtonLocalBindings == true;
            if (wpf48LocalBindings) capabilities = [.. capabilities, "buttonLocalBindings"];
            wpf48ButtonCount = reply.ButtonVisualCount == true;
            if (wpf48ButtonCount) capabilities = [.. capabilities, "buttonVisualCount"];
            catalogBindings = reply.CatalogBindings == true;
            if (catalogBindings) capabilities = [.. capabilities, "bindings"];
            catalogProperties = reply.CatalogProperties == true;
            if (catalogProperties) capabilities = [.. capabilities, "dpValueSource", "dpMetadata"];
            wpfTitles = reply.WindowTitles == true;
            if (wpfTitles) capabilities = [.. capabilities, "windowTitle"];
            passiveSummaries = reply.PassiveSummaries == true;
            if (passiveSummaries) capabilities = [.. capabilities, "boundText", "commands", "modelCommands"];
            wpfModelCommands = reply.ModelCommands == true;
            if (wpfModelCommands) capabilities = [.. capabilities, "modelCommands", "evaluateCommands"];
            wpfCommandDecimal = reply.DecimalCommandParameter == true;
            if (wpfCommandDecimal) capabilities = [.. capabilities, "decimalCommandParameter"];
            wpfExecution = reply.CommandExecution == true;
            if (wpfExecution) capabilities = [.. capabilities, "executeCommand"];
            wpfInvalidation = reply.LayoutInvalidation == true;
            if (wpfInvalidation) capabilities = [.. capabilities, "invalidateLayout"];
            wpfWatches = reply.PropertyWatches == true;
            if (wpfWatches) capabilities = [.. capabilities, "watchDpChanges"];
            wpfBindingStatuses = reply.BindingStatusWatches == true;
            if (wpfBindingStatuses) capabilities = [.. capabilities, "watchBindingStatus"];
            wpfBindingParts = reply.BindingPartWatches == true;
            if (wpfBindingParts) capabilities = [.. capabilities, "watchBindingPart"];
            wpfBooleanWatches = reply.BooleanWatches == true;
            if (wpfBooleanWatches) capabilities = [.. capabilities, "watchBooleanChanges"];
            wpfEvents = reply.RoutedEvents == true || reply.PassiveEvents == true;
            if (wpfEvents) capabilities = [.. capabilities, limited ? "passiveEvents" : "routedEvents"];
            wpfFrames = reply.RenderStats == true;
            if (wpfFrames) capabilities = [.. capabilities, "renderStats"];
            wpfRetention = reply.BindingRetention == true;
            if (wpfRetention) capabilities = [.. capabilities, "bindingRetention"];
            wpfRows = reply.BindingRows == true;
            if (wpfRows) capabilities = [.. capabilities, "bindingRows"];
            wpfScroll = reply.Scrolling == true;
            if (wpfScroll) capabilities = [.. capabilities, "scrollToElement"];
            wpfResourceReports = reply.ResourceReports == true;
            if (wpfResourceReports) capabilities = [.. capabilities, "reportedStaticResources"];
            wpfNestedScroll = reply.NestedScrolling == true;
            if (wpfNestedScroll) capabilities = [.. capabilities, "nestedScroll"];
            if (selected.SelectedServer.HasValue)
                return Result(new { success = true, targetId = address, reply.Mode, reply.ReusedExistingHost, capabilities });
            return Result(new { success = true, targetId = address, reply.Mode, capabilities });
        }, TimeSpan.FromSeconds(8), cancellationToken);

    public Task<CallToolResult> Summary(string targetId, CancellationToken cancellationToken, string kind = "buttons") =>
        kind switch
        {
            "buttons" => ReadAsync(targetId, "summary", null, cancellationToken),
            "commands" => ReadAsync(targetId, "commands", null, cancellationToken),
            "boundText" => ReadAsync(targetId, "fields", null, cancellationToken),
            _ => Task.FromResult(Failure("InvalidKind", "Use buttons, boundText or commands."))
        };

    public Task<CallToolResult> Binding(string targetId, string elementId, CancellationToken cancellationToken) =>
        Focus(targetId, "binding", elementId, cancellationToken);

    public Task<CallToolResult> ReadNumber(string targetId, string elementId, CancellationToken cancellationToken) =>
        Focus(targetId, "number", elementId, cancellationToken);

    public Task<CallToolResult> Inspect(string targetId, string elementId, CancellationToken cancellationToken) =>
        Focus(targetId, "inspect", elementId, cancellationToken);

    private Task<CallToolResult> Focus(string targetId, string method, string elementId, CancellationToken cancellationToken) =>
        elementId is not { Length: 32 } || !Guid.TryParseExact(elementId, "N", out _)
            ? Task.FromResult(Failure("InvalidElement", "Use an elementId from the latest summary."))
            : ReadAsync(targetId, method, elementId, cancellationToken);

    public Task<CallToolResult> Disconnect(string targetId, CancellationToken cancellationToken) =>
        ExecuteAsync(_ =>
        {
            if ((pipe == null && !HasWinUi) || targetId != address) return Task.FromResult(Stale());
            Reset();
            return Task.FromResult(Result(new { success = true }));
        }, TimeSpan.FromSeconds(5), cancellationToken);

    private Task<CallToolResult> ReadAsync(string targetId, string method, string? elementId, CancellationToken cancellationToken) =>
        ExecuteAsync(async token =>
        {
            if (method == "inspect" && HasWinUi && targetId == address)
                return await WinUiButton(targetId, elementId!, token);
            if (pipe == null || targetId != address) return Stale();
            if (selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }

            if (selected.SelectedServer.HasValue && !InspectionProtocol.SupportsAttach(method))
                return Failure("Unsupported", "Use the existing target value. Attached sessions cannot run source getters.");
            var reply = await Exchange(method, elementId, token);
            if (reply.Runtime != null) throw new InvalidDataException();

            if (method == "number" && reply is { Number: { } read, Binding: null, Observation: null, Summary: null })
            {
                return read.Status switch
                {
                    "Observed" when read.Value != null => Result(new { success = true, targetId, elementId,
                        read.Value, sourceEvaluated = true }),
                    "SourceReadConsumed" => Failure(read.Status, "The getter was already attempted. Do not retry."),
                    "GetterFailed" => Failure(read.Status, "The app getter failed. Do not retry."),
                    "Unsupported" => Failure(read.Status, "Use the existing target value. The getter was not called."),
                    "StaleElement" => Failure(read.Status, "The instance changed. Do not retry the getter."),
                    _ => throw new InvalidDataException()
                };
            }
            if (reply.Number != null) throw new InvalidDataException();
            if (elementId == null && reply is { Summary: { Elements.Count: <= 64 } summary, Observation: null, Binding: null })
                return Result(new { success = true, targetId, summary.Elements, summary.Truncated });
            if (method == "binding" && reply is { Summary: null, Observation: null })
            {
                if (reply.Binding is not { } binding)
                    return Failure("StaleElement", "Get a fresh boundText summary and identify the intended field again.");
                return Result(new { success = true, targetId, elementId, binding.BindingStatus,
                    binding.BindingPath, binding.TextState, binding.VisibleText, binding.SourceEvaluated,
                    binding.SourceReadAvailable });
            }
            if (method == "inspect" && reply is { Observation: { Path.Count: <= 32 } observation, Summary: null, Binding: null })
            {
                if (observation.Status == ObservationStatus.StaleTarget)
                    return Failure("StaleElement", "Get a fresh summary and identify the intended row again.");
                if (observation.Status is not (ObservationStatus.Observed or ObservationStatus.Incomplete)
                    || observation.Path.Count == 0)
                    throw new InvalidDataException();
                return Result(new { success = true, targetId, elementId, observation.Status,
                    observation.Path, observation.CommandBinding, observation.CommandEvaluated });
            }
            throw new InvalidDataException();
        }, TimeSpan.FromSeconds(8), cancellationToken);

    private async Task<InspectionResponse> Exchange(string method, string? elementId, CancellationToken token,
        TreeQuery? query = null, PropertyQuery? property = null, int? highlightMilliseconds = null,
        CommandQuery? command = null, ModelReadRequest? read = null, ModelEditRequest? edit = null,
        BindingUpdateRequest? update = null, PropertyChange? change = null, WatchRequest? watch = null,
        RoutedQuery? routed = null, RouteRequest? trace = null, RetentionRequest? retention = null)
    {
        var field = wpf48LocalBindings && method == "bindings" && elementId != null &&
            property is { Recursive: false, ResourceKey: null, Cursor: null } ? ButtonField.Find(property.PropertyName) : null;
        if (wpf48 && !(method switch
            {
                "ping" => elementId == null,
                "count" => elementId == null || wpf48ButtonCount,
                "summary" => wpf48Buttons && elementId == null,
                "inspect" => wpf48Buttons && elementId != null,
                "bindings" => field != null,
                _ => false
            }))
            throw new UnsupportedProfileMethod();
        if (wpf8 && (!InspectionProtocol.SupportsWpf8(method) || method == "bindings" && !catalogBindings ||
            method is "source" or "metadata" && !catalogProperties ||
            method is "traceRoute" or "eventHandlers" && !wpfEvents ||
            method is "fields" or "binding" or "commands" or "listCommands" && !passiveSummaries))
            throw new UnsupportedProfileMethod();
        var request = field != null ? new InspectionRequest(++sequence, field.Operation, grant, elementId)
            : new InspectionRequest(++sequence, method, grant, elementId, query, property,
            highlightMilliseconds, command, read, edit, update, change, watch, Trace: trace, Routed: routed, Retention: retention);
        await InspectionProtocol.WriteAsync(pipe!, request, token);
        var reply = method == "screenshot"
            ? await PipeFrame.ReadImageAsync(pipe!, token)
            : await InspectionProtocol.ReadAsync<InspectionResponse>(pipe!, token);
        if (field != null)
        {
            if (reply.ButtonBinding is not { } found ||
                reply != new InspectionResponse(sequence, grant, ButtonBinding: found)) throw new InvalidDataException();
            reply = new(sequence, grant, Property: found.ToProperty(field));
        }
        if (!ValidTitleReply(method, reply) || reply.ButtonBinding != null || reply.ButtonLocalBindings != null || reply.PassiveSummaries != null ||
            wpf8 && (reply.Binding?.SourceReadAvailable == true || reply.Observation?.CommandEvaluated == true) ||
            reply.Id != sequence || reply.TargetId != grant || reply.Mode != null ||
            (method == "count") != (reply.Visuals != null) || (method is "tree" or "logical") != (reply.Tree != null) ||
            InspectionProtocol.IsPropertyRead(method) != (reply.Property != null) ||
            reply.LayoutInvalidation != null || (method == "invalidateLayout") != (reply.Invalidation != null) ||
            reply.BindingPartWatches != null || reply.BindingStatusWatches != null ||
            (method == "watchBinding") != (reply.BindingStatuses != null) ||
            reply.PropertyWatches != null || reply.BooleanWatches != null || (method == "watchProperty") != (reply.History != null) ||
            !ValidEventReply(method, reply, wpf8) ||
            reply.RenderStats != null || (method == "renderStats") != (reply.Frames != null) ||
            reply.BindingRetention != null || (method is "retention" or "rowRetention") != (reply.Retention != null) ||
            (method == "rowRetention" ? reply.BindingRows != true : reply.BindingRows != null) ||
            reply.Scrolling != null || reply.NestedScrolling != null || reply.ResourceReports != null ||
            (method is "scroll" or "nestedScroll") != (reply.Scroll != null) ||
            reply.ModelCommands != null || reply.CommandExecution != null || reply.DecimalCommandParameter != null ||
            reply.CatalogBindings != null || reply.CatalogProperties != null || reply.NamedButtons != null || reply.ButtonVisualCount != null ||
            wpf8 && method is "source" or "metadata" && (reply.Property is not { } readback ||
                reply != new InspectionResponse(sequence, grant, Property: readback) ||
                !PropertyCatalog.ValidRead(method, property?.PropertyName, readback)) ||
            wpf8 && reply.Property?.Scan is { } scan && (scan.Coverage != "wpf-catalog" || scan.Update != null) ||
            CommandQuery.Method(method) != (reply.Command != null) ||
            (method == "readModelProperty") != (reply.Reading != null) ||
            (method == "editModelProperty") != (reply.Edited != null) ||
            (method == "updateBinding") != (reply.Updated != null) ||
            (method == "changeProperty") != (reply.Changed != null) ||
            (method == "screenshot") != (reply.Image != null) ||
            (method == "highlight") != (reply.Highlight != null) ||
            reply.ReusedExistingHost != null || reply.Error != null || selected?.IsCurrent() != true)
            throw new InvalidDataException();
        return reply;
    }

    private async Task<CallToolResult> ExecuteAsync(Func<CancellationToken, Task<CallToolResult>> operation,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        // Tools stay mutually exclusive. One foreground caller can wait for
        // an internal resource poll without spuriously failing as Busy.
        if (!await foreground.WaitAsync(0, cancellationToken))
            return Failure("Busy", "Wait for the current request to finish.");
        try { return await ExecuteSerialized(operation, timeout, cancellationToken); }
        finally { foreground.Release(); }
    }

    private async Task<CallToolResult> ExecuteSerialized(Func<CancellationToken, Task<CallToolResult>> operation,
        TimeSpan timeout, CancellationToken cancellationToken, bool poll = false, bool finishExchange = false)
    {
        if (!await gate.WaitAsync(poll ? 0 : Timeout.Infinite, cancellationToken))
            return Failure("Busy", "Wait for the current request to finish.");
        try
        {
            // A cancelled resource request can leave the queue immediately. Once the
            // exchange begins, finish it within its own timeout to preserve the pipe.
            using var limit = finishExchange ? new CancellationTokenSource() :
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            var result = await operation(limit.Token);
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (UnsupportedProfileMethod)
        {
            return Failure("Unsupported", wpf48
                ? "Check namedButtons and buttonLocalBindings. Select one button and one supported property without recursion."
                : "Use the capabilities listed by connect for this .NET 8 WPF window.");
        }
        catch (OperationCanceledException)
        {
            Reset();
            cancellationToken.ThrowIfCancellationRequested();
            return Failure("Timeout", "The session ended. Check the debug window and reconnect.");
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or
            InvalidOperationException or JsonException or UnauthorizedAccessException)
        {
            Reset();
            return Stale();
        }
        finally { gate.Release(); }
    }

    private void Reset()
    {
#if LOCAL_HTTP
        observations?.Clear();
#endif
        candidates.Clear();
        winUiChoices.Clear();
        winApp?.Dispose();
        winApp = null;
        winSdk?.Dispose();
        winSdk = null;
        validationSelection = null;
        stateRoot = null;
        sdkElement = null;
        sdkVisualRow = null;
        visualContinuation = null;
        fieldId = null;
        fieldPath = null;
        pipe?.Dispose();
        pipe = null;
        selected = null;
        address = null;
        grant = default;
        wpf8 = false;
        wpf48 = false;
        wpf48Buttons = false;
        wpf48ButtonCount = false;
        wpf48LocalBindings = false;
        catalogBindings = false;
        catalogProperties = false;
        passiveSummaries = wpfTitles = false;
        wpfModelCommands = false;
        wpfExecution = false;
        wpfCommandDecimal = false;
        wpfInvalidation = false;
        wpfWatches = false;
        wpfBindingStatuses = false;
        wpfBindingParts = false;
        wpfBooleanWatches = false;
        wpfEvents = false;
        wpfFrames = false;
        wpfRetention = false;
        wpfRows = false;
        wpfScroll = false;
        wpfResourceReports = false;
        wpfNestedScroll = false;
        commandPage = null;
        modelPage = null;
        modelRead = null;
        modelEdit = null;
        bindingUpdate = null;
        localSelection = null;
    }

    public void Dispose() => Reset();

    // Caller-supplied identifiers can only narrow already enabled endpoints.
    private readonly record struct TargetScope(int? ProcessId, long? WindowHandle)
    {
        internal bool Specified => ProcessId != null || WindowHandle != null;
        internal bool Matches(WindowEndpoint endpoint) =>
            (ProcessId == null || endpoint.Owner.Id == ProcessId) &&
            (WindowHandle == null || endpoint.Handle == WindowHandle);
    }

    private static CallToolResult StaleWpfChoice() =>
        Failure("StaleChoice", "Request a fresh list. For older WPF hosts use the known processId and windowHandle.");

    private static CallToolResult NotEnabled() =>
        Failure("TargetNotEnabled", "No enabled endpoint matches the requested target. Do not switch apps.");

    private static CallToolResult Stale() =>
        Failure("StaleTarget", "Use the current targetId or request a new connection.");

    internal static CallToolResult Failure(string code, string next) =>
        Result(new { success = false, code, next }, true);

    private static CallToolResult Result(object body, bool error = false)
    {
        var payload = JsonSerializer.SerializeToElement(body, Json);
        return new CallToolResult
        {
            IsError = error,
            StructuredContent = payload,
            Content = [new TextContentBlock { Text = payload.GetRawText() }]
        };
    }
}
