using System.IO;
using System.IO.Pipes;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed class WinUiSdkClient : IDisposable
{
    private readonly NamedPipeClientStream stream;
    private readonly WinUiSdkEndpoint endpoint;
    private Guid session;
    internal bool CustomValidation { get; private set; }
    internal bool VisualStates { get; private set; }
    internal bool NamedElements { get; private set; }
    internal bool LayoutGeometry { get; private set; }
    internal bool LayoutInvalidation { get; private set; }
    internal bool PropertyWatches { get; private set; }
    internal bool EventTracing { get; private set; }
    internal bool RenderStats { get; private set; }
    internal bool BindingRetention { get; private set; }
    internal bool Scrolling { get; private set; }
    internal bool ContentTrees { get; private set; }
    internal bool DataInspection { get; private set; }
    internal bool ModelCommands { get; private set; }
    internal bool CommandExecution { get; private set; }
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
            client.CustomValidation = hello.CustomValidation == true;
            client.VisualStates = hello.VisualStates == true;
            client.NamedElements = hello.NamedElements == true;
            client.LayoutGeometry = hello.LayoutGeometry == true;
            client.LayoutInvalidation = hello.LayoutInvalidation == true;
            client.PropertyWatches = hello.PropertyWatches == true;
            client.EventTracing = hello.EventTracing == true;
            client.RenderStats = hello.RenderStats == true;
            client.BindingRetention = hello.BindingRetention == true;
            client.Scrolling = hello.Scrolling == true;
            client.ContentTrees = hello.ContentTrees == true;
            client.DataInspection = hello.DataInspection == true;
            client.ModelCommands = hello.ModelCommands == true;
            client.CommandExecution = hello.CommandExecution == true;
            client.BindingUpdates = hello.BindingUpdates == true;
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal async Task Ping(CancellationToken token) => await Exchange("ping", token);

    internal Task<WinUiMessage> Select(string key, CancellationToken token) => Exchange("selectField", token, key);

    internal Task<WinUiMessage> Validation(string? key, long? generation, CancellationToken token) =>
        Exchange("validation", token, key, generation);

    internal Task<WinUiMessage> SelectRoot(string key, CancellationToken token) =>
        Exchange("selectRoot", token, rootKey: key);

    internal Task<WinUiMessage> States(string key, long generation, CancellationToken token) =>
        Exchange("states", token, generation: generation, rootKey: key);

    internal Task<WinUiMessage> ClearRoot(CancellationToken token) => Exchange("clearRoot", token);

    internal Task<WinUiMessage> SelectElement(string name, CancellationToken token) =>
        Exchange("selectElement", token, sdkName: name);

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

    internal async Task<TreeResult> Logical(long generation, TreeQuery query, CancellationToken token) =>
        (await Exchange("logical", token, generation: generation, treeQuery: query)).Tree!;

    internal async Task<ScrollReport> Scroll(long generation, CancellationToken token) =>
        (await Exchange("scroll", token, generation: generation)).Scroll!;

    internal async Task<RetentionReply> Observe(long generation, RetentionRequest request, CancellationToken token) =>
        (await Exchange("retention", token, generation: generation, retention: request)).Cohort!;

    internal async Task<RouteReply> Trace(long generation, RouteRequest request, CancellationToken token) =>
        (await Exchange("traceRoute", token, generation: generation, trace: request)).Route!;

    internal async Task<WatchReply> Watch(long generation, WatchRequest request, CancellationToken token) =>
        (await Exchange("watchProperty", token, generation: generation, watch: request)).History!;

    private async Task<WinUiMessage> Exchange(string method, CancellationToken token,
        string? key = null, long? generation = null, string? rootKey = null, string? sdkName = null,
        int? duration = null, string? property = null, CommandQuery? command = null, string? cursor = null,
        ModelReadRequest? read = null, ModelEditRequest? edit = null, BindingUpdateRequest? update = null,
        WatchRequest? watch = null, RouteRequest? trace = null, RetentionRequest? retention = null,
        TreeQuery? treeQuery = null)
    {
        if (!Window.IsCurrent()) throw new InvalidDataException();
        var request = new WinUiMessage(WinUiMessage.Current, ++sequence, endpoint.Registration, session, method,
            ValidationKey: key, Generation: generation, RootKey: rootKey, SdkName: sdkName, Duration: duration,
            PropertyName: property, ModelCursor: cursor, Command: command, ModelRead: read, Edit: edit, Update: update,
            Watch: watch, Trace: trace, Retention: retention, Query: treeQuery);
        if (!request.ValidRequest(CustomValidation, VisualStates, NamedElements, LayoutGeometry, DataInspection,
            ModelCommands, CommandExecution, BindingUpdates, LayoutInvalidation, PropertyWatches, EventTracing, RenderStats,
            BindingRetention, Scrolling, ContentTrees))
            throw new InvalidDataException();
        await request.Write(stream, token);
        var response = await WinUiMessage.Read(stream, token);
        if (!response.ValidResponse(request) || !Window.IsCurrent())
            throw new InvalidDataException();
        return response;
    }

    public void Dispose() => stream.Dispose();
}
