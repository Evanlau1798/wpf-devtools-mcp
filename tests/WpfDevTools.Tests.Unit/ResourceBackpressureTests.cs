#if LOCAL_HTTP
using System.Text.Json;
using System.Threading.Channels;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WpfDevTools.Mcp.Server;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ResourceBackpressureTests
{
    private const string Uri = "xaml-devtools://observations/selected";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationReleasesObservationWhileNotificationSendIsBlocked(bool session)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var resources = new ObservationResources();
        var selected = new Observation();
        var other = new Observation();
        resources.Start(false, "selected", selected.Access);
        resources.Start(true, "other", other.Access);
        await using var transport = new BlockingTransport();
        await using var server = McpServer.Create(transport, new McpServerOptions
        {
            ProtocolVersion = session ? "2025-11-25" : "2026-07-28",
            Capabilities = new() { Resources = new() { Subscribe = true } }
        });
        var handlers = resources.Handlers(session);
        Task? feed = null;
        try
        {
            if (session)
            {
                feed = resources.Stream(transport, ct => Task.Delay(Timeout.Infinite, ct), stop.Token);
                await handlers.SubscribeToResourcesHandler!(new(server, Request("resources/subscribe"),
                    new SubscribeRequestParams { Uri = Uri }), timeout.Token);
            }
            else
            {
                feed = handlers.SubscriptionsListenHandler!(new(server, Request("subscriptions/listen"),
                    new SubscriptionsListenRequestParams
                    {
                        Notifications = new() { ResourceSubscriptions = [Uri] }
                    }), stop.Token).AsTask();
            }
            await transport.Blocked.Task.WaitAsync(timeout.Token);
            Assert.False(feed.IsCompleted);
            Assert.Equal(0, selected.Stops);
            Assert.Equal(0, other.Stops);
            var read = await handlers.ReadResourceHandler!(new(server, Request("resources/read"),
                new ReadResourceRequestParams { Uri = Uri }), timeout.Token);
            Assert.Equal(Uri, Assert.Single(read.Contents).Uri);
        }
        finally
        {
            stop.Cancel();
            if (feed != null)
            {
                try { await feed.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (OperationCanceledException) when (feed.IsCanceled) { }
            }
        }
        Assert.Equal(1, selected.Stops);
        Assert.Equal(0, other.Stops);
        Assert.Equal(1, transport.Attempts);
    }

    private static JsonRpcRequest Request(string method) => new() { Id = new RequestId(1L), Method = method };

    private sealed class Observation
    {
        internal int Stops;
        internal Task<CallToolResult> Access(string action, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (action == "stop") Interlocked.Increment(ref Stops);
            return Task.FromResult(new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(new { lastSequence = 1 })
            });
        }
    }

    private sealed class BlockingTransport : ITransport
    {
        private readonly Channel<JsonRpcMessage> incoming = Channel.CreateUnbounded<JsonRpcMessage>();
        internal readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Attempts;
        public string? SessionId => null;
        public ChannelReader<JsonRpcMessage> MessageReader => incoming.Reader;

        public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
        {
            if (message is not JsonRpcNotification { Method: "notifications/resources/updated" }) return;
            Interlocked.Increment(ref Attempts);
            Blocked.TrySetResult();
            // A deterministic transport send that cannot finish until cancelled.
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            incoming.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
#endif
