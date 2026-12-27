#if LOCAL_HTTP
using System.Net.Http;
using System.Security.Cryptography;
using ModelContextProtocol.Client;
#endif
using System.IO.Pipes;
using System.Windows;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    [InlineData(false, true, null)]
    [InlineData(true, null, true)]
    [InlineData(true, true, false)]
    public async Task Net48OlderSdkAcceptsOnlyAnExactHelloAndWholeWindowCounts(
        bool reject, bool? buttons, bool? buttonCount)
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var window = new Window { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var processId = Environment.ProcessId;
            var windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            using var host = new NamedPipeServerStream($"WpfDevTools.Inspector.v1.{processId}.{windowHandle}",
                PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var opening = client.Tool("connect", new { processId, windowHandle }, success: !reject);
            await host.WaitForConnectionAsync(stop.Token);
            Assert.True(WindowEndpoint.GetNamedPipeClientProcessId(host.SafePipeHandle, out var peer));
            Assert.Equal(client.HostId, peer);
            var grant = Guid.NewGuid();
            await Respond(1, "connect", new(1, grant, Mode: "wpf-sdk-net48",
                NamedButtons: buttons, ButtonVisualCount: buttonCount,
                PropertyWatches: reject && buttonCount == null ? true : null));
            var opened = await opening;
            if (reject)
            {
                Assert.Equal("InvalidHandshake", opened.GetProperty("code").GetString());
                return;
            }
            var capabilities = opened.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()).ToArray();
            Assert.Equal(buttons == true ? new[] { "namedButtons", "isEnabled", "visualCount" } : ["visualCount"], capabilities);
            var targetId = opened.GetProperty("targetId").GetString()!;
            if (buttons == null)
            {
                var summary = await client.Tool("get_ui_summary", new { targetId }, success: false);
                Assert.Equal("Unsupported", summary.GetProperty("code").GetString());
            }
            var rejected = await client.Tool("get_bindings",
                new { targetId, elementId = Guid.NewGuid().ToString("N"), propertyName = "Command" }, success: false);
            Assert.Equal("Unsupported", rejected.GetProperty("code").GetString());
            var subtree = await client.Tool("get_visual_count",
                new { targetId, elementId = Guid.NewGuid().ToString("N") }, success: false);
            Assert.Equal("Unsupported", subtree.GetProperty("code").GetString());
            var count = client.Tool("get_visual_count", new { targetId });
            await Respond(2, "count", new(2, grant, Visuals: new(9)));
            Assert.Equal(9, (await count).GetProperty("total").GetInt32());
            var pong = client.Tool("ping", new { targetId });
            await Respond(3, "ping", new(3, grant, Runtime: new(".NET Framework 4.8", "X64")));
            Assert.Equal("wpf-dispatcher", (await pong).GetProperty("probe").GetString());

            async Task Respond(int id, string method, InspectionResponse answer)
            {
                Assert.Equal(new InspectionRequest(id, method, id == 1 ? Guid.Empty : grant, null),
                    await InspectionProtocol.ReadAsync<InspectionRequest>(host, stop.Token));
                await InspectionProtocol.WriteAsync(host, answer, stop.Token);
            }
        }
        finally { window.Close(); }
    }

#if LOCAL_HTTP
    [WpfTheory]
    [InlineData("streamable", "2025-11-25", null)]
    [InlineData("sse", "2024-11-05", null)]
    [InlineData("streamable", "2025-11-25", true)]
    [InlineData("sse", "2024-11-05", true)]
    [InlineData("streamable", "2025-11-25", true, true)]
    [InlineData("sse", "2024-11-05", true, true)]
    [InlineData("streamable", "2025-11-25", true, true, true)]
    [InlineData("sse", "2024-11-05", true, true, true)]
    public async Task LocalHttpRefusesNet48BeforeIssuingAnUnusableTarget(string mode, string version, bool? buttons,
        bool? buttonCount = null, bool? localBindings = null)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = limit.Token;
        var window = new Window { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        int pid = Environment.ProcessId;
        long handle = new WindowInteropHelper(window).Handle.ToInt64();
        using var process = StartLocal(mode, "wpf", pid.ToString(), handle.ToString());
        try
        {
            using var host = new NamedPipeServerStream($"WpfDevTools.Inspector.v1.{pid}.{handle}",
                PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var output = process.StandardOutput;
            Assert.Equal("wpf-devtools-local/1", await output.ReadLineAsync(token));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await process.StandardInput.BaseStream.WriteAsync(key, token);
            await process.StandardInput.BaseStream.FlushAsync(token);
            var uri = new Uri((await output.ReadLineAsync(token))!);
            Assert.Equal("http", uri.Scheme);
            Assert.Equal("127.0.0.1", uri.Host);
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false });
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = uri, TransportMode = mode == "sse" ? HttpTransportMode.Sse : HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string,string> { ["Authorization"] = "Bearer " + Convert.ToHexString(key) }
            }, http);
            CryptographicOperations.ZeroMemory(key);
            await using var client = await McpClient.CreateAsync(transport,
                new McpClientOptions { ProtocolVersion = version }, cancellationToken: token);
            var opening = client.CallToolAsync("connect", new Dictionary<string,object?>
            {
                ["framework"] = "wpf", ["processId"] = pid, ["windowHandle"] = handle
            }, cancellationToken: token);
            await host.WaitForConnectionAsync(token);
            Assert.True(WindowEndpoint.GetNamedPipeClientProcessId(host.SafePipeHandle, out var peer));
            Assert.Equal(process.Id, peer);
            Assert.Equal(new InspectionRequest(1, "connect", Guid.Empty, null),
                await InspectionProtocol.ReadAsync<InspectionRequest>(host, token));
            await InspectionProtocol.WriteAsync(host, new InspectionResponse(1, Guid.NewGuid(),
                Mode: "wpf-sdk-net48", NamedButtons: buttons, ButtonVisualCount: buttonCount,
                ButtonLocalBindings: localBindings), token);
            var result = await opening;
            Assert.True(result.IsError);
            var body = result.StructuredContent!.Value;
            Assert.Equal("Unsupported", body.GetProperty("code").GetString());
            Assert.Contains("STDIO", body.GetProperty("next").GetString());
            Assert.False(body.TryGetProperty("targetId", out _));
            Assert.Equal(0, await host.ReadAsync(new byte[1], token));
        }
        finally
        {
            process.StandardInput.Close();
            window.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
    }
#endif
}
