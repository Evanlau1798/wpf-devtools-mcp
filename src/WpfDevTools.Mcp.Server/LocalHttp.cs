#if LOCAL_HTTP
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace WpfDevTools.Mcp.Server;

// A cooperating Host owns one short-lived MCP session. No machine settings, shared
// secrets, discovery endpoint, credentials on the command line, or public listener.
internal static class LocalHttp
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int which);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(IntPtr handle);

    public static async Task<int> Run(string[] args, McpServerOptions options, PreviewSession session)
    {
        if (args is not [_, "streamable" or "sse", "wpf" or "winui", var pid, var hwnd] ||
            !int.TryParse(pid, out int expectedPid) || expectedPid <= 0 ||
            !long.TryParse(hwnd, out long expectedHandle) || expectedHandle <= 0 ||
            GetFileType(GetStdHandle(-10)) != 3 || GetFileType(GetStdHandle(-11)) != 3) return 64;

        bool old = args[1] == "sse";
        int used = 0;
        Task<CallToolResult> Connect(string framework, int processId, long windowHandle, CancellationToken cancellationToken)
        {
            if (framework != args[2] || processId != expectedPid || windowHandle != expectedHandle ||
                Interlocked.Exchange(ref used, 1) != 0)
                return Task.FromResult(PreviewSession.Failure("InvalidTarget",
                    "Use the exact target selected by the owner. A new connection needs a new session."));
            return session.Connect(cancellationToken, framework: framework, processId: processId, windowHandle: windowHandle);
        }

        var tools = options.ToolCollection!;
        options.ToolCollection = [
            new StrictTool(McpServerTool.Create(Connect, new McpServerToolCreateOptions
            {
                Name = "connect", Description = "Connect once to the exact framework, PID and window handle selected by the Host.",
                ReadOnly = false, Destructive = false, OpenWorld = false
            })),
            .. tools.Where(t => t.ProtocolTool.Name is "disconnect" or "ping" or "get_visual_tree"
                or "select_winui_field" or "watch_dp_changes" or "trace_routed_events")
        ];
        options.ServerInstructions = "One host-selected debug window. Use the exact framework, processId and windowHandle " +
            "with connect. Never guess them. Use get_visual_tree for WPF, winui-existing or a WinUI SDK visualSubtree selection. " +
            "For other WinUI modes check providers before select_winui_field. Use only tools listed by this transport. " +
            "A new session needs a fresh selection.";
        options.ProtocolVersion = old ? "2024-11-05" : "2025-11-25";
        var resources = old ? null : session.EnableResources();

        // Signal readiness before the owner writes its random key, so an older STDIO
        // server never receives any key material as JSON-RPC input.
        using var input = Console.OpenStandardInput();
        byte[] key = new byte[32];
        try
        {
            Console.WriteLine("wpf-devtools-local/1");
            await Task.Run(() => input.ReadExactly(key)).WaitAsync(TimeSpan.FromSeconds(10));
            if (key.AsSpan().IndexOfAnyExcept((byte)0) < 0) return 64;
            return await Listen(input, key, old, options, resources);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException)
        {
            return 64;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static async Task<int> Listen(Stream input, byte[] key, bool old, McpServerOptions options,
        ObservationResources? resources)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var stop = lifetime.Token;
        var ownerClosed = Task.Run(() => input.ReadByte());
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelCore().UseSockets().ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxConcurrentConnections = 6;
            k.Limits.MaxRequestBodySize = 16384;
            k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
            k.Listen(IPAddress.Loopback, 0);
        });

        await using var app = builder.Build();
        await using var endpoint = new LocalHttpSession(old, options, key, lifetime, resources);
        app.Run(endpoint.Handle);
        if (ownerClosed.IsCompleted) return 64;
        await app.StartAsync(stop);
        try
        {
            var origin = new Uri(app.Urls.Single());
            if (origin.Host != "127.0.0.1" || origin.Scheme != "http") return 64;
            Console.WriteLine(new Uri(origin, old ? "/events" : "/mcp").AbsoluteUri);
            await Task.WhenAny(ownerClosed, Task.Delay(Timeout.Infinite, stop));
        }
        finally
        {
            lifetime.Cancel();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await app.StopAsync(shutdown.Token);
        }
        return 0;
    }
}
#endif
