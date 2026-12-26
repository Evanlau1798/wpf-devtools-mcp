#if LOCAL_HTTP
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

// One MCP transport per POST. Only the owner-scoped diagnostic delegates persist.
internal static class MetadataPost
{
    internal const string Version = "2026-07-28";
    private const string ProtocolKey = "io.modelcontextprotocol/protocolVersion";
    private const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    internal static bool HasVersion(JsonElement body) =>
        Field(Field(Field(body, "params"), "_meta"), ProtocolKey).ValueKind != JsonValueKind.Undefined;

    internal static async Task Handle(HttpContext context, JsonElement body, JsonRpcMessage message,
        McpServerOptions owner, McpServerHandlers resources, Func<bool> select, CancellationToken token)
    {
        var headers = context.Request.Headers;
        var response = context.Response;
        var parameters = Field(body, "params");
        var meta = Field(parameters, "_meta");
        string? version = Text(meta, ProtocolKey);
        string? method = Text(body, "method");
        string? key = method switch
        {
            "tools/call" or "prompts/get" => "name",
            "resources/read" => "uri",
            _ => null
        };
        string? mirror = headers["Mcp-Name"].Count == 1 ? headers["Mcp-Name"][0] : null;
        if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(method) ||
            headers["Mcp-Protocol-Version"].Count != 1 || headers["Mcp-Protocol-Version"][0] != version ||
            headers["Mcp-Method"].Count != 1 || headers["Mcp-Method"][0] != method ||
            (key == null ? headers.ContainsKey("Mcp-Name") : string.IsNullOrEmpty(mirror) ||
                Text(parameters, key) is not { } name || McpHeaderEncoder.DecodeValue(mirror) != name))
        {
            await Error(-32020, "Header mismatch");
            return;
        }
        if (version != Version)
        {
            await Error(-32022, "Unsupported protocol version", new { requested = version, supported = new[] { Version } });
            return;
        }
        var info = Field(meta, "io.modelcontextprotocol/clientInfo");
        if (Field(meta, CapabilitiesKey).ValueKind != JsonValueKind.Object ||
            info.ValueKind != JsonValueKind.Undefined &&
            (Text(info, "name") == null || Text(info, "version") == null))
        {
            await Error(-32602, "Expected client capabilities.");
            return;
        }
        // Unsupported probes must leave the host free to negotiate a legacy handshake.
        if (message is JsonRpcRequest && method is not ("server/discover" or "tools/list" or "tools/call" or
            "resources/list" or "resources/templates/list" or "resources/read" or "subscriptions/listen"))
        {
            await Error(-32601, "Method not found");
            return;
        }
        if (message is not JsonRpcRequest)
        {
            response.StatusCode = 202;
            return;
        }
        if (!select()) { response.StatusCode = 409; return; }
        var options = new McpServerOptions
        {
            ProtocolVersion = Version, ToolCollection = owner.ToolCollection, ServerInfo = owner.ServerInfo,
            ServerInstructions = owner.ServerInstructions,
            Capabilities = new() { Resources = new() { Subscribe = true }, Tools = new() },
            Handlers = resources
        };
        var transport = new StreamableHttpServerTransport { Stateless = true };
        message.Context = new JsonRpcMessageContext { ProtocolVersion = version };
        await using var server = McpServer.Create(transport, options);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        var worker = server.RunAsync(request.Token);
        try
        {
            response.ContentType = "text/event-stream";
            await transport.HandlePostRequestAsync(message, response.Body, first =>
            {
                if (first is JsonRpcError error)
                    response.StatusCode = error.Error.Code switch
                    {
                        -32601 => 404,
                        -32022 or -32020 or -32600 or -32602 => 400,
                        _ => 200
                    };
                return ValueTask.CompletedTask;
            }, token);
        }
        finally
        {
            request.Cancel();
            try { await worker.WaitAsync(TimeSpan.FromSeconds(4)); }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        }

        async Task Error(int code, string reason, object? data = null)
        {
            response.StatusCode = code == -32601 ? 404 : 400;
            var id = Field(body, "id");
            await response.WriteAsJsonAsync(new { jsonrpc = "2.0",
                id = id.ValueKind == JsonValueKind.Undefined ? (JsonElement?)null : id,
                error = new { code, message = reason, data } }, token);
        }
    }
}
#endif
