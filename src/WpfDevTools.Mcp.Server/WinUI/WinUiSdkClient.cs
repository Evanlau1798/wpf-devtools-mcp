using System.IO;
using System.IO.Pipes;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed class WinUiSdkClient : IDisposable
{
    private readonly NamedPipeClientStream stream;
    private readonly WinUiSdkEndpoint endpoint;
    private Guid session;
    internal bool WindowTitles { get; private set; }
    internal PublishedRuntime? ManagedRuntime { get; private set; }
    internal bool CustomValidation { get; private set; }
    internal bool VisualStates { get; private set; }
    internal bool NamedElements { get; private set; }
    internal bool LayoutGeometry { get; private set; }
    internal bool LayoutInvalidation { get; private set; }
    internal bool BooleanWatches { get; private set; }
    internal bool VisibilityWatches { get; private set; }
    internal bool ThicknessProperties { get; private set; }
    internal bool BooleanProperties { get; private set; }
    internal bool PropertyWatches { get; private set; }
    internal bool EventTracing { get; private set; }
    internal bool FocusRoutes { get; private set; }
    internal bool RenderStats { get; private set; }
    internal bool BindingRetention { get; private set; }
    internal bool BindingRows { get; private set; }
    internal bool Scrolling { get; private set; }
    internal bool NestedScrolling { get; private set; }
    internal bool BindingSubtrees { get; private set; }
    internal bool VisualCounts { get; private set; }
    internal bool VisualSubtrees { get; private set; }
    internal bool RepeaterVisualRows { get; private set; }
    internal bool ListViewVisualRows { get; private set; }
    internal bool ContentTrees { get; private set; }
    internal bool XamlSnippets { get; private set; }
    internal bool DeclaredNames { get; private set; }
    internal bool LayoutBindings { get; private set; }
    internal bool ListBindings { get; private set; }
    internal bool TemplateBindings { get; private set; }
    internal bool ExplicitStyles { get; private set; }
    internal bool PropertyMetadata { get; private set; }
    internal bool ButtonState { get; private set; }
    internal bool RegisteredHandlers { get; private set; }
    internal bool LayoutValues { get; private set; }
    internal bool DataInspection { get; private set; }
    internal bool ModelCommands { get; private set; }
    internal bool CommandExecution { get; private set; }
    internal bool DecimalCommandParameter { get; private set; }
    internal bool BindingUpdates { get; private set; }
    private long sequence;
    internal WindowEndpoint Window => endpoint.Window;

    private WinUiSdkClient(WinUiSdkEndpoint endpoint, NamedPipeClientStream stream)
        => (this.endpoint, this.stream) = (endpoint, stream);

    internal static async Task<WinUiSdkClient> Connect(WinUiSdkEndpoint endpoint, CancellationToken token)
    {
        var stream = await endpoint.Window.ConnectPipeAsync(endpoint.PipeName, token);
        var client = new WinUiSdkClient(endpoint, stream);
        try
        {
            var hello = await client.Exchange("connect", token);
            client.session = hello.Session;
            client.ManagedRuntime = hello.ManagedRuntime;
            client.WindowTitles = hello.WindowTitles == true;
            client.CustomValidation = hello.CustomValidation == true;
            client.VisualStates = hello.VisualStates == true;
            client.NamedElements = hello.NamedElements == true;
            client.LayoutGeometry = hello.LayoutGeometry == true;
            client.LayoutInvalidation = hello.LayoutInvalidation == true;
            client.BooleanWatches = hello.BooleanWatches == true;
            client.VisibilityWatches = hello.VisibilityWatches == true;
            client.ThicknessProperties = hello.ThicknessProperties == true;
            client.BooleanProperties = hello.BooleanProperties == true;
            client.PropertyWatches = hello.PropertyWatches == true;
            client.EventTracing = hello.EventTracing == true;
            client.FocusRoutes = hello.FocusRoutes == true;
            client.RenderStats = hello.RenderStats == true;
            client.BindingRetention = hello.BindingRetention == true;
            client.BindingRows = hello.BindingRows == true;
            client.Scrolling = hello.Scrolling == true;
            client.NestedScrolling = hello.NestedScrolling == true;
            client.BindingSubtrees = hello.BindingSubtrees == true;
            client.VisualCounts = hello.VisualCounts == true;
            client.VisualSubtrees = hello.VisualSubtrees == true;
            client.RepeaterVisualRows = hello.RepeaterVisualRows == true;
            client.ListViewVisualRows = hello.ListViewVisualRows == true;
            client.ContentTrees = hello.ContentTrees == true;
            client.XamlSnippets = hello.XamlSnippets == true;
            client.DeclaredNames = hello.DeclaredNames == true;
            client.LayoutBindings = hello.LayoutBindings == true;
            client.ListBindings = hello.ListBindings == true;
            client.TemplateBindings = hello.TemplateBindings == true;
            client.ExplicitStyles = hello.ExplicitStyles == true;
            client.PropertyMetadata = hello.PropertyMetadata == true;
            client.ButtonState = hello.ButtonState == true;
            client.RegisteredHandlers = hello.RegisteredHandlers == true;
            client.LayoutValues = hello.LayoutValues == true;
            client.DataInspection = hello.DataInspection == true;
            client.ModelCommands = hello.ModelCommands == true;
            client.CommandExecution = hello.CommandExecution == true;
            client.DecimalCommandParameter = hello.DecimalCommandParameter == true;
            client.BindingUpdates = hello.BindingUpdates == true;
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal async Task<NativeCaption> ReadTitle(CancellationToken token) =>
        (await Exchange("windowTitle", token)).Caption!;

    internal async Task Ping(CancellationToken token) => await Exchange("ping", token);

    internal Task<WinUiMessage> Select(string key, CancellationToken token) => Exchange("selectField", token, key);

    internal Task<WinUiMessage> Validation(string? key, long? generation, CancellationToken token) =>
        Exchange("validation", token, key, generation);

    internal Task<WinUiMessage> SelectRoot(string key, CancellationToken token) =>
        Exchange("selectRoot", token, rootKey: key);

    internal Task<WinUiMessage> States(string key, long generation, CancellationToken token) =>
        Exchange("states", token, generation: generation, rootKey: key);

    internal Task<WinUiMessage> ClearRoot(CancellationToken token) => Exchange("clearRoot", token);

    internal Task<WinUiMessage> SelectElement(string name, CancellationToken token, bool list = false) =>
        Exchange(list ? "selectList" : "selectElement", token, sdkName: name);

    internal Task<WinUiMessage> SelectRealizedRow(string name, int index, CancellationToken token) =>
        Exchange("selectRealizedRow", token, sdkName: name, realizedIndex: index);

    internal Task<WinUiMessage> ClearElement(CancellationToken token) => Exchange("clearElement", token);

    internal Task<WinUiMessage> Highlight(long generation, int duration, CancellationToken token) =>
        Exchange("highlight", token, generation: generation, duration: duration);

    internal Task<WinUiMessage> InvalidateLayout(long generation, CancellationToken token) =>
        Exchange("invalidateLayout", token, generation: generation);

    internal Task<WinUiMessage> Geometry(long generation, CancellationToken token) =>
        Exchange("geometry", token, generation: generation);

    internal Task<WinUiMessage> InspectData(string method, long generation, string? property, CancellationToken token,
        string? cursor) =>
        Exchange(method, token, generation: generation, property: property, cursor: cursor);

    internal async Task<BindingUpdated> UpdateBinding(long generation, BindingUpdateRequest request,
        CancellationToken token) =>
        (await Exchange("updateBinding", token, generation: generation, update: request)).Updated!;

    internal async Task<ModelEditResult> EditModelProperty(long generation, ModelEditRequest request,
        CancellationToken token) =>
        (await Exchange("editModelProperty", token, generation: generation, edit: request)).Edited!;

    internal async Task<ModelReading> ReadModelProperty(long generation, ModelReadRequest request,
        CancellationToken token) =>
        (await Exchange("readModelProperty", token, generation: generation, read: request)).Reading!;

    internal async Task<CommandReport> Commands(string method, long generation, CommandQuery query,
        CancellationToken token) =>
        (await Exchange(method, token, generation: generation, command: query)).CommandResult!;

    internal async Task<FrameReport> Frames(CancellationToken token) =>
        (await Exchange("renderStats", token)).Frames!;

    internal Task<WinUiMessage> Template(long generation, CancellationToken token) =>
        Exchange("template", token, generation: generation);

    internal Task<WinUiMessage> Styles(long generation, CancellationToken token) =>
        Exchange("styles", token, generation: generation);

    internal Task<WinUiMessage> LayoutValue(long generation, string property, CancellationToken token) =>
        Exchange("layoutValue", token, generation: generation, property: property);

    internal Task<WinUiMessage> Metadata(long generation, string property, CancellationToken token) =>
        Exchange("metadata", token, generation: generation, property: property);

    internal Task<WinUiMessage> ObserveButton(long generation, CancellationToken token) =>
        Exchange("buttonState", token, generation: generation);

    internal Task<WinUiMessage> Registrations(long generation, string eventName, CancellationToken token) =>
        Exchange("registeredHandlers", token, generation: generation, registeredEvent: eventName);

    internal Task<WinUiMessage> Names(long generation, string? filter, CancellationToken token) =>
        Exchange("scope", token, generation: generation, sdkName: filter);

    internal Task<WinUiMessage> VisualCount(long? generation, CancellationToken token) =>
        Exchange(generation == null ? "contentCount" : "subtreeCount", token, generation: generation);

    internal Task<WinUiMessage> Xaml(long generation, CancellationToken token) =>
        Exchange("xaml", token, generation: generation);

    internal async Task<TreeResult> Tree(long generation, TreeQuery query, bool logical, CancellationToken token) =>
        (await Exchange(logical ? "logical" : "visual", token, generation: generation, treeQuery: query)).Tree!;

    internal async Task<ScrollReport> Scroll(long generation, CancellationToken token, bool nested) =>
        (await Exchange(nested ? "nestedScroll" : "scroll", token, generation: generation)).Scroll!;

    internal async Task<RetentionReply> Observe(long generation, RetentionRequest request,
        CancellationToken token, bool sampleRows) => (await Exchange(sampleRows ? "rowRetention" : "retention",
            token, generation: generation, retention: request)).Cohort!;

    internal async Task<RouteReply> Trace(long generation, RouteRequest request, CancellationToken token) =>
        (await Exchange("traceRoute", token, generation: generation, trace: request)).Route!;

    internal async Task<WatchReply> Watch(long generation, WatchRequest request, CancellationToken token) =>
        (await Exchange("watchProperty", token, generation: generation, watch: request)).History!;

    private async Task<WinUiMessage> Exchange(string method, CancellationToken token,
        string? key = null, long? generation = null, string? rootKey = null, string? sdkName = null,
        int? duration = null, string? property = null, CommandQuery? command = null, string? cursor = null,
        ModelReadRequest? read = null, ModelEditRequest? edit = null, BindingUpdateRequest? update = null,
        WatchRequest? watch = null, RouteRequest? trace = null, RetentionRequest? retention = null,
        TreeQuery? treeQuery = null, string? registeredEvent = null, int? realizedIndex = null)
    {
        if (!Window.IsCurrent()) throw new InvalidDataException();
        var request = new WinUiMessage(WinUiMessage.Current, ++sequence, endpoint.Registration, session, method,
            ValidationKey: key, Generation: generation, RootKey: rootKey, SdkName: sdkName, Duration: duration,
            PropertyName: property, ModelCursor: cursor, Command: command, ModelRead: read, Edit: edit, Update: update,
            Watch: watch, Trace: trace, Retention: retention, Query: treeQuery) { RegisteredEvent = registeredEvent, RealizedIndex = realizedIndex };
        if (!request.ValidRequest(CustomValidation, VisualStates, NamedElements, LayoutGeometry, DataInspection,
            ModelCommands, CommandExecution, BindingUpdates, LayoutInvalidation, PropertyWatches, EventTracing, RenderStats,
            BindingRetention, Scrolling, ContentTrees, xamlSnippets: XamlSnippets, declaredNames: DeclaredNames,
            metadataAvailable: PropertyMetadata, stylesAvailable: ExplicitStyles, layoutBindings: LayoutBindings,
            templateBindings: TemplateBindings, layoutValues: LayoutValues, registeredHandlers: RegisteredHandlers,
            listBindings: ListBindings, bindingRows: BindingRows, nestedScrolling: NestedScrolling, buttonState: ButtonState,
            decimalCommandParameter: DecimalCommandParameter, visualSubtrees: VisualSubtrees,
            bindingSubtrees: BindingSubtrees, visualCounts: VisualCounts, booleanProperties: BooleanProperties,
            thicknessProperties: ThicknessProperties, repeaterVisualRows: RepeaterVisualRows, visibilityWatches: VisibilityWatches,
            listViewVisualRows: ListViewVisualRows))
            throw new InvalidDataException();
        await request.Write(stream, token);
        var response = await WinUiMessage.Read(stream, token);
        if (!response.ValidResponse(request) || !Window.IsCurrent())
            throw new InvalidDataException();
        return response;
    }

    public void Dispose() => stream.Dispose();
}
