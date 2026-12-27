#if LOCAL_HTTP
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

internal sealed class LocalHttpSession(bool old, McpServerOptions options, byte[] key, CancellationTokenSource lifetime,
    ObservationResources resources) :
    IAsyncDisposable
{
    private const string JuneVersion = "2025-06-18";
    private const string VersionHeader = "Mcp-Protocol-Version";
    private readonly string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private StreamableHttpServerTransport? modern;
    private SseResponseStreamTransport? legacy;
    private Task? worker;
    private int initialized, stream, budget = 512;

    private bool Authorized(string header)
    {
        if (header.Length != 7 + 64 || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        Span<byte> provided = stackalloc byte[32];
        try
        {
            return Convert.FromHexString(header.AsSpan(7), provided, out _, out int count) == System.Buffers.OperationStatus.Done &&
                count == provided.Length && CryptographicOperations.FixedTimeEquals(key, provided);
        }
        finally { CryptographicOperations.ZeroMemory(provided); }
    }

    internal async Task Handle(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        if (!IPAddress.Loopback.Equals(context.Connection.RemoteIpAddress) ||
            request.Host.Value != $"127.0.0.1:{context.Connection.LocalPort}" || request.Headers.ContainsKey("Origin"))
        { response.StatusCode = 403; return; }
        if (!Authorized(request.Headers.Authorization.ToString())) { response.StatusCode = 401; return; }
        if (lifetime.IsCancellationRequested || request.QueryString.HasValue ||
            request.Path.Value != (old && request.Method == "GET" ? "/events" : "/mcp"))
        { response.StatusCode = 404; return; }
        string session = request.Headers["Mcp-Session-Id"].ToString();
        if (session.Length > 0 && (old || session != id)) { response.StatusCode = 404; return; }
        if ((old || request.Method != "POST") && request.Headers.TryGetValue(VersionHeader, out var version) &&
            version.ToString() != options.ProtocolVersion && Volatile.Read(ref initialized) != 2)
        { response.StatusCode = 400; return; }
        if (Interlocked.Decrement(ref budget) < 0) { response.StatusCode = 429; return; }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, context.RequestAborted);
        try
        {
            if (request.Method == "POST")
            {
                await Post(context, session, linked.Token);
                return;
            }
            if (Volatile.Read(ref initialized) == 2)
            {
                response.Headers.Allow = "POST";
                response.StatusCode = 405;
                return;
            }
            if (!old && session.Length == 0) { response.StatusCode = 400; return; }
            if (!old && modern == null) { response.StatusCode = 404; return; }
            if (!old && request.Method == "DELETE")
            {
                response.StatusCode = 204;
                await response.CompleteAsync();
                lifetime.Cancel();
                return;
            }
            if (request.Method != "GET") { response.StatusCode = 405; return; }
            if (!Accepts(request, "text/event-stream")) { response.StatusCode = 406; return; }
            if (Interlocked.Exchange(ref stream, 1) != 0)
            {
                // The pinned SDK cannot reopen its standalone GET. Tell Streamable
                // clients to use POST responses instead, without ending the session.
                if (old) { response.StatusCode = 409; return; }
                response.Headers.Allow = "POST, DELETE";
                response.StatusCode = 405;
                return;
            }
            response.ContentType = "text/event-stream";
            if (old)
            {
                legacy = new SseResponseStreamTransport(response.Body, "/mcp", id);
                worker = Serve(legacy);
                await resources.Stream(legacy, legacy.RunAsync, linked.Token);
            }
            else await resources.Stream(modern!, ct => modern!.HandleGetRequestAsync(response.Body, ct), linked.Token);
        }
        catch (Exception e) when (e is JsonException or FormatException or BadHttpRequestException)
        {
            if (!response.HasStarted) response.StatusCode = 400;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        finally
        {
            // Old SSE owns the transport. Modern POSTs do not depend on a concurrent GET.
            if (old && request.Method == "GET" && response.HasStarted) lifetime.Cancel();
        }
    }

    private static bool Accepts(HttpRequest request, string type) => request.GetTypedHeaders().Accept?
        .Any(item => item.Quality != 0 && string.Equals(item.MediaType.Value, type, StringComparison.OrdinalIgnoreCase)) == true;

    private async Task Post(HttpContext context, string session, CancellationToken token)
    {
        var request = context.Request;
        var response = context.Response;
        if (!request.HasJsonContentType()) { response.StatusCode = 415; return; }
        if (!old && (!Accepts(request, "application/json") || !Accepts(request, "text/event-stream")))
        { response.StatusCode = 406; return; }
        using var body = await JsonDocument.ParseAsync(request.Body, new JsonDocumentOptions
            { AllowDuplicateProperties = false, MaxDepth = 24 }, token);
        var message = body.RootElement.Deserialize<JsonRpcMessage>(McpJsonUtilities.DefaultOptions);
        if (message is not (JsonRpcRequest or JsonRpcNotification))
        { response.StatusCode = 400; return; }
        // Dual-era clients may mirror method and name even on a legacy initialize.
        // The modern discriminator is the version, not either of those headers.
        if (!old && (request.Headers[VersionHeader].ToString() == MetadataPost.Version ||
            MetadataPost.HasVersion(body.RootElement)))
        {
            if (session.Length != 0) { response.StatusCode = 400; return; }
            await MetadataPost.Handle(context, body.RootElement, message, options, resources.Handlers(session: false),
                () => Interlocked.CompareExchange(ref initialized, 2, 0) != 1, token);
            return;
        }
        if (Volatile.Read(ref initialized) == 2) { response.StatusCode = 409; return; }
        if (old && legacy == null) { response.StatusCode = 404; return; }
        if (message is JsonRpcRequest { Method: "initialize" })
        {
            // The SDK gives the server's configured version precedence. Keep the
            // default for unknown proposals; a supplied header must match our reply.
            string? selected = options.ProtocolVersion;
            if (!old && body.RootElement.TryGetProperty("params", out var parameters) &&
                parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out var proposed) &&
                proposed.ValueKind == JsonValueKind.String && proposed.ValueEquals(JuneVersion))
                selected = JuneVersion;
            if (request.Headers.TryGetValue(VersionHeader, out var header) && header.ToString() != selected)
            { response.StatusCode = 400; return; }
            if (session != "" || Interlocked.CompareExchange(ref initialized, 1, 0) != 0)
            { response.StatusCode = 409; return; }
            if (!old)
            {
                options.ProtocolVersion = selected;
                modern = new StreamableHttpServerTransport { SessionId = id };
                worker = Serve(modern);
                response.Headers["Mcp-Session-Id"] = id;
            }
        }
        else if (Volatile.Read(ref initialized) == 0 || !old && (session != id || modern == null))
        { response.StatusCode = 400; return; }

        if (request.Headers.TryGetValue(VersionHeader, out var supplied) && supplied.ToString() != options.ProtocolVersion)
        { response.StatusCode = 400; return; }
        if (old)
        {
            await legacy!.OnMessageReceivedAsync(message, token);
            response.StatusCode = 202;
            return;
        }
        if (message is JsonRpcRequest) response.ContentType = "text/event-stream";
        else response.StatusCode = 202;
        await modern!.HandlePostRequestAsync(message, response.Body, token);
    }

    private async Task Serve(ITransport transport)
    {
        try
        {
            options.Handlers = resources.Handlers(session: true);
            options.Capabilities = new() { Resources = new() { Subscribe = true }, Tools = new() };
            await using var server = McpServer.Create(transport, options);
            await server.RunAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { lifetime.Cancel(); }
    }

    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        if (worker != null) await worker.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
#endif
