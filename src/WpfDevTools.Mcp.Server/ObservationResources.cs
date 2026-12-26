#if LOCAL_HTTP
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private ObservationResources? observations;

    private void Observe(bool route, string status, string id,
        Func<string, CancellationToken, Task<CallToolResult>> access)
    {
        if (observations == null) return;
        if (status == "stopped") observations.Forget(id);
        if (status != "started") return;
        observations.Start(route, id, (action, limit) =>
        {
            Task<CallToolResult> Access(CancellationToken ct) => access(action == "stop" ? "stop" : "read", ct);
            var timeout = TimeSpan.FromSeconds(10);
            // Only periodic updates may skip a busy turn. Reads and the initial
            // subscription check need a definite answer for the requested URI.
            return ExecuteSerialized(Access, timeout, limit, poll: action == "poll", finishExchange: true);
        });
    }

    internal ObservationResources EnableResources() => observations = new();
}

internal sealed partial class ObservationResources
{
    private const string Prefix = "xaml-devtools://observations/";
    private const string Correlation = "io.modelcontextprotocol/subscriptionId";
    private sealed class Entry(string uri, Func<string, CancellationToken, Task<CallToolResult>> access)
    {
        internal string Uri => uri;
        internal Task<CallToolResult> Access(string action, CancellationToken token) => access(action, token);
        internal int Listening;
    }

    private volatile Entry? property;
    private volatile Entry? route;
    private bool Current(Entry entry) => entry == property || entry == route;
    internal void Start(bool events, string id, Func<string, CancellationToken, Task<CallToolResult>> access)
    {
        var entry = new Entry(Prefix + id, access);
        if (events) route = entry;
        else property = entry;
    }

    internal void Clear() => property = route = null;
    internal void Forget(string id)
    {
        if (property?.Uri == Prefix + id) property = null;
        if (route?.Uri == Prefix + id) route = null;
    }

    internal McpServerHandlers Handlers(bool session)
    {
        var handlers = new McpServerHandlers();
        handlers.ListResourcesHandler = (_, _) => ValueTask.FromResult(new ListResourcesResult { Resources = [] });
        handlers.ListResourceTemplatesHandler = (_, _) => ValueTask.FromResult(new ListResourceTemplatesResult
        {
            ResourceTemplates = [new() { Name = "Observation", UriTemplate = Prefix + "{subscriptionId}", MimeType = "application/json" }]
        });
        handlers.ReadResourceHandler = Read;
        if (session)
        {
            handlers.SubscribeToResourcesHandler = Subscribe;
            handlers.UnsubscribeFromResourcesHandler = Unsubscribe;
        }
        else handlers.SubscriptionsListenHandler = Listen;
        return handlers;
    }

    private async ValueTask<ReadResourceResult> Read(RequestContext<ReadResourceRequestParams> request, CancellationToken token)
    {
        var entry = new[] { property, route }.FirstOrDefault(e => e != null && request.Params?.Uri == e.Uri);
        if (entry != null)
        {
            var result = await entry.Access("read", token);
            if (result.IsError != true && Current(entry))
                return new ReadResourceResult { Contents = [new TextResourceContents
                {
                    Uri = entry.Uri, MimeType = "application/json", Text = result.StructuredContent!.Value.GetRawText()
                }] };
        }
        throw new McpException("Use the URI of a current observation.");
    }

    private async ValueTask<EmptyResult> Listen(RequestContext<SubscriptionsListenRequestParams> request, CancellationToken token)
    {
        JsonObject Tag() => new()
        {
            [Correlation] = JsonSerializer.SerializeToNode(request.JsonRpcRequest.Id, McpJsonUtilities.DefaultOptions)
        };
        Task Notify(string method, JsonObject data)
        {
            data["_meta"] = Tag();
            return request.Server.SendMessageAsync(new JsonRpcNotification { Method = method, Params = data }, token);
        }
        var active = new Dictionary<Entry, long>();
        var held = new List<Entry>();
        try
        {
            var requested = request.Params?.Notifications.ResourceSubscriptions;
            foreach (var entry in new[] { property, route })
            {
                if (entry == null || requested?.Contains(entry.Uri) != true ||
                    Interlocked.CompareExchange(ref entry.Listening, 1, 0) != 0) continue;
                held.Add(entry);
                var first = await entry.Access("read", token);
                if (first.IsError != true && Current(entry))
                    active.Add(entry, first.StructuredContent!.Value.GetProperty("lastSequence").GetInt64());
            }
            JsonObject filters = new();
            var accepted = new JsonArray();
            foreach (var entry in active.Keys.ToArray())
            {
                if (Current(entry)) accepted.Add(entry.Uri);
                else active.Remove(entry);
            }
            if (accepted.Count != 0) filters["resourceSubscriptions"] = accepted;
            await Notify("notifications/subscriptions/acknowledged", new() { ["notifications"] = filters });
            foreach (var (entry, last) in active)
                if (last > 0 && Current(entry)) await Update(entry);

            while (active.Count != 0)
            {
                await Task.Delay(150, token);
                foreach (var entry in active.Keys.ToArray())
                {
                    token.ThrowIfCancellationRequested();
                    if (!Current(entry)) { active.Remove(entry); continue; }
                    var result = await entry.Access("poll", token);
                    var data = result.StructuredContent!.Value;
                    if (result.IsError == true)
                    {
                        if (data.GetProperty("code").GetString() != "Busy") active.Remove(entry);
                        continue;
                    }
                    long last = data.GetProperty("lastSequence").GetInt64();
                    if (last <= active[entry] || !Current(entry)) continue;
                    active[entry] = last;
                    await Update(entry);
                }
            }
            return new EmptyResult { Meta = Tag() };
        }
        finally
        {
            try
            {
                if (token.IsCancellationRequested)
                    foreach (var entry in active.Keys)
                        if (Current(entry)) await entry.Access("stop", CancellationToken.None);
            }
            finally
            {
                foreach (var entry in held) Interlocked.Exchange(ref entry.Listening, 0);
            }
        }

        Task Update(Entry entry) => Notify("notifications/resources/updated", new() { ["uri"] = entry.Uri });
    }
}
#endif
