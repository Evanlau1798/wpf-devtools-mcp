#if LOCAL_HTTP
using System.IO;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class ObservationResources
{
    // The 2025 transport has a single standalone GET. A POST's request
    // token ends too soon to own these notifications.
    private readonly SemaphoreSlim delivery = new(1, 1);
    private readonly Dictionary<Entry, long> subscriptions = [];
    private bool streaming;

    private async ValueTask<EmptyResult> Subscribe(RequestContext<SubscribeRequestParams> request, CancellationToken token)
    {
        var entry = new[] { property, route }.FirstOrDefault(e => e != null && request.Params?.Uri == e.Uri);
        if (entry == null || (await entry.Access("read", token)).IsError == true)
            throw new McpException("Use the URI of a current observation.");
        await delivery.WaitAsync(token);
        try
        {
            if (!streaming) throw new McpException("Open the session GET stream before subscribing.");
            if (!Current(entry)) throw new McpException("Use the URI of a current observation.");
            subscriptions.TryAdd(entry, 0);
            return new();
        }
        finally { delivery.Release(); }
    }

    private async ValueTask<EmptyResult> Unsubscribe(RequestContext<UnsubscribeRequestParams> request, CancellationToken token)
    {
        await delivery.WaitAsync(token);
        try
        {
            var entry = subscriptions.Keys.FirstOrDefault(e => e.Uri == request.Params?.Uri);
            if (entry != null) subscriptions.Remove(entry);
            return new();
        }
        finally { delivery.Release(); }
    }

    internal async Task Stream(StreamableHttpServerTransport transport, Stream output, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stream = transport.HandleGetRequestAsync(output, stop.Token);
        try
        {
            await delivery.WaitAsync(token);
            try { streaming = !stream.IsCompleted; }
            finally { delivery.Release(); }
            while (!stream.IsCompleted)
            {
                await Task.Delay(150, token);
                await delivery.WaitAsync(token);
                try
                {
                    foreach (var entry in subscriptions.Keys.ToArray())
                    {
                        if (!Current(entry)) { subscriptions.Remove(entry); continue; }
                        var result = await entry.Access("poll", token);
                        var data = result.StructuredContent!.Value;
                        if (result.IsError == true)
                        {
                            if (data.GetProperty("code").GetString() != "Busy") subscriptions.Remove(entry);
                            continue;
                        }
                        long last = data.GetProperty("lastSequence").GetInt64();
                        if (last <= subscriptions[entry] || !Current(entry)) continue;
                        await transport.SendMessageAsync(new JsonRpcNotification
                        {
                            Method = "notifications/resources/updated",
                            Params = new System.Text.Json.Nodes.JsonObject { ["uri"] = entry.Uri }
                        }, token);
                        subscriptions[entry] = last;
                    }
                }
                finally { delivery.Release(); }
            }
        }
        finally
        {
            stop.Cancel();
            await delivery.WaitAsync();
            try
            {
                streaming = false;
                foreach (var entry in subscriptions.Keys)
                    if (Current(entry)) await entry.Access("stop", CancellationToken.None);
                subscriptions.Clear();
            }
            finally { delivery.Release(); }
            await stream;
        }
    }
}
#endif
