using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    // The caller keeps the session gate throughout. Do not schedule a worker that can
    // outlive the selection, use a different MCP connection, or race a stop request.
    private Task<CallToolResult> Subscription(string action, long afterSequence, string method,
        McpServer? server, CancellationToken cancellationToken,
        Func<string, long, CancellationToken, Task<CallToolResult>> inspect) =>
        ExecuteAsync(async token =>
        {
            if (action != "follow") return await inspect(action, afterSequence, token);
            if (server == null)
                return Failure("Unsupported", "Follow requires a notification-capable MCP connection. Use read instead.");

            long cursor = afterSequence, missed = 0;
            int notificationCount = 0;
            // The ring is populated by framework callbacks, not sampled UI values.
            // Each read repeats the target, element, lifetime and subscription checks.
            for (int i = 0; ; i++)
            {
                if (i != 0) await Task.Delay(100, token);
                var page = await inspect("read", cursor, token);
                if (page.IsError == true) return page;
                var data = page.StructuredContent!.Value;
                long last = data.GetProperty("lastSequence").GetInt64();
                if (last != cursor)
                {
                    await server.SendNotificationAsync(method, data, Json, token);
                    cursor = last;
                    missed += data.GetProperty("missed").GetInt64();
                    notificationCount++;
                }
                if (i == 10)
                    return Result(new
                    {
                        success = true, status = "followed", targetId = data.GetProperty("targetId"),
                        elementId = data.GetProperty("elementId"), subscriptionId = data.GetProperty("subscriptionId"),
                        afterSequence, lastSequence = cursor, missed, notificationCount
                    });
            }
        }, TimeSpan.FromSeconds(10), cancellationToken);
}
