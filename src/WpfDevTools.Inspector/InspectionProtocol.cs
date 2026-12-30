using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using static WpfDevTools.Inspector.PipeFrame;

[assembly: InternalsVisibleTo("WpfDevTools.Tests.Unit")]
[assembly: InternalsVisibleTo("WpfDevTools.Mcp.Server")]

namespace WpfDevTools.Inspector;

internal sealed record InspectionRequest(long Id, string Method, Guid TargetId, string? ElementId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeQuery? Tree = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyQuery? Property = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? HighlightMilliseconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommandQuery? Command = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReadRequest? ModelRead = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelEditRequest? Edit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingUpdateRequest? Update = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyChange? Change = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchRequest? Watch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteRequest? Trace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RoutedQuery? Routed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionRequest? Retention = null);

internal sealed record TargetRuntime(string Framework, string Architecture);

internal sealed record InspectionResponse(long Id, Guid TargetId, string? Error = null,
    ButtonSummary? Summary = null, EnabledObservation? Observation = null, BindingObservation? Binding = null,
    NumberRead? Number = null, string? Mode = null, bool? ReusedExistingHost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TargetRuntime? Runtime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VisualTally? Visuals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TreeResult? Tree = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyResult? Property = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Highlight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementImage? Image = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ModelCommands = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CommandExecution = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CommandReport? Command = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelReading? Reading = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelEditResult? Edited = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingUpdated? Updated = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PropertyChanged? Changed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LayoutInvalidation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Scrolling = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NestedScrolling = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScrollReport? Scroll = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingRetention = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingRows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionReply? Retention = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RenderStats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrameReport? Frames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RoutedEvents = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PassiveEvents = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RoutedReport? Events = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PropertyWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BooleanWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? VisibilityWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WatchReply? History = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RouteReply? Route = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Invalidation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ResourceReports = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DecimalCommandParameter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CatalogBindings = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ButtonLocalBindings = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ButtonBinding? ButtonBinding = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NamedButtons = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ButtonVisualCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingStatusWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BindingHistory? BindingStatuses = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BindingPartWatches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CatalogProperties = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PassiveSummaries = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? WindowTitles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeCaption? Caption = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SynchronousBindingStatusWatches = null);

// Private inspector pipe only. MCP over stdio uses the SDK's newline framing.
internal static class InspectionProtocol
{
    internal const int MaxHighlightMilliseconds = 30_000;

    internal const string Wpf8Mode = "wpf-sdk-net8";

    internal const string Wpf8LaunchMode = "wpf-launch-net8";

    internal const string Wpf8AttachMode = "wpf-attach-net8";

    internal static InspectionResponse Wpf8Hello(Guid target, bool launch = false, bool? reuse = null,
        bool catalogBindings = false, bool booleanWatches = false, bool catalogProperties = false,
        bool passiveSummaries = false, bool windowTitles = false, bool passiveEvents = false, bool visibilityWatches = false,
        bool synchronousBindingStatusWatches = false) =>
        new(1, target, Mode: reuse.HasValue ? Wpf8AttachMode : launch ? Wpf8LaunchMode : Wpf8Mode,
            ReusedExistingHost: reuse, PropertyWatches: true, BooleanWatches: booleanWatches ? true : null,
            CatalogBindings: catalogBindings ? true : null, CatalogProperties: catalogProperties ? true : null,
            PassiveSummaries: passiveSummaries ? true : null, WindowTitles: windowTitles ? true : null,
            PassiveEvents: passiveEvents ? true : null, VisibilityWatches: visibilityWatches ? true : null,
            SynchronousBindingStatusWatches: synchronousBindingStatusWatches ? true : null);

    internal static bool SupportsWpf8(string method, bool synchronousBindingStatusWatches = false) =>
        method is "windowTitle" or "ping" or "summary" or "inspect" or "count" or "tree" or "logical" or "watchProperty" or "bindings"
            or "source" or "metadata" or "fields" or "binding" or "commands" or "listCommands" or "traceRoute" or "eventHandlers" ||
        method == "watchBinding" && synchronousBindingStatusWatches;

    // Explicit command operations never authorize a binding getter read.
    internal static bool SupportsAttach(string method) =>
        IsPassiveRead(method) || method is "highlight" or "screenshot" or "evaluateCommands" or "executeCommand"
            or "readModelProperty" or "editModelProperty" or "updateBinding" or "changeProperty" or "invalidateLayout" or "watchProperty" or "watchBinding"
            or "raiseEvent" or "traceRoute" or "renderStats" or "retention" or "rowRetention" or "scroll" or "nestedScroll";

    internal static bool IsPassiveRead(string method) =>
        method is "summary" or "inspect" or "fields" or "commands" or "binding" or "ping" or "count" or "tree"
            || method is "windowTitle" or "logical" or "listCommands" or "eventHandlers" || IsPropertyRead(method);

    internal static bool IsPropertyRead(string method) =>
        method is "bindings" or "source" or "metadata" or "validation" or "viewModel" or "scope" or "xaml"
            or "styles" or "template" or "triggers" or "resources" or "layout" or "clipping";

    public static Task<T> ReadAsync<T>(Stream stream, CancellationToken cancellation) =>
        PipeFrame.ReadAsync<T>(stream, cancellation);

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken cancellation)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Scan: { } scan } reply)
        {
            var code = scan.Validation == null ? "BindingLimit" : "ValidationLimit";
            bytes = JsonSerializer.SerializeToUtf8Bytes(reply with { Property = new(code) }, Options);
        }
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.ViewModel: not null } model)
            bytes = JsonSerializer.SerializeToUtf8Bytes(model with { Property = new("ViewModelLimit") }, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Scope: not null } scope)
            bytes = JsonSerializer.SerializeToUtf8Bytes(scope with { Property = new("ScopeLimit") }, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Xaml: not null } xaml)
            bytes = JsonSerializer.SerializeToUtf8Bytes(xaml with { Property = new("XamlLimit") }, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Styles: not null } styles)
            bytes = JsonSerializer.SerializeToUtf8Bytes(styles with { Property = new("StyleLimit") }, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Template: not null } template)
            bytes = JsonSerializer.SerializeToUtf8Bytes(template with { Property = new("TemplateLimit") }, Options);
        if (bytes.Length > MaxBytes && message is InspectionResponse { Property.Triggers: not null } triggers)
            bytes = JsonSerializer.SerializeToUtf8Bytes(triggers with { Property = new("TriggerLimit") }, Options);
        if (message is InspectionResponse { Image.Png.Length: > 0 and <= ElementImage.MaxPngBytes })
            await PipeFrame.WriteImageAsync(stream, bytes, cancellation).ConfigureAwait(false);
        else
            await PipeFrame.WriteAsync(stream, bytes, cancellation).ConfigureAwait(false);
    }
}

internal static partial class PipeFrame
{
    private const int ImageBytes = ((ElementImage.MaxPngBytes + 2) / 3) * 4 + 1024;

    // Only the server waiting for an explicit image reply may allocate a larger frame.
    internal static Task<InspectionResponse> ReadImageAsync(Stream stream, CancellationToken cancellation) =>
        ReadFrame<InspectionResponse>(stream, cancellation, ImageBytes);

    internal static Task WriteImageAsync(Stream stream, byte[] bytes, CancellationToken cancellation) =>
        WriteFrame(stream, bytes, cancellation, ImageBytes);
}
