using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("current")]
    [InlineData("wrong-registration")]
    [InlineData("wrong-version")]
    [InlineData("wrong-session")]
    [InlineData("wrong-sequence")]
    public async Task WinUiSdkPinsARealPipeAndChecksEveryReply(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await using var client = new Client();
            await client.Initialize();
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            int processId = Environment.ProcessId;
            Guid registration = Guid.NewGuid();
            using var endpoint = new NamedPipeServerStream($"WpfDevTools.WinUI.v1.{processId}.{windowHandle}.{registration:N}",
                PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var session = Guid.NewGuid();
            async Task Serve()
            {
                await endpoint.WaitForConnectionAsync(timeout.Token);
                var hello = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal(1, hello.GetProperty("version").GetInt32());
                Assert.Equal("connect", hello.GetProperty("method").GetString());
                Assert.Equal(1, hello.GetProperty("id").GetInt32());
                Assert.Equal(registration, hello.GetProperty("registration").GetGuid());
                Assert.Equal(Guid.Empty, hello.GetProperty("session").GetGuid());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = scenario == "wrong-version" ? 2 : 1, id = 1, session,
                    registration = scenario == "wrong-registration" ? Guid.NewGuid() : registration,
                    method = "connect"
                }, timeout.Token);
                if (scenario is "wrong-version" or "wrong-registration") return;
                var ping = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("ping", ping.GetProperty("method").GetString());
                Assert.Equal(2, ping.GetProperty("id").GetInt32());
                Assert.Equal(session, ping.GetProperty("session").GetGuid());
                Assert.Equal(registration, ping.GetProperty("registration").GetGuid());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = scenario == "wrong-sequence" ? 1 : 2, registration,
                    session = scenario == "wrong-session" ? Guid.NewGuid() : session, method = "ping"
                }, timeout.Token);
            }
            var serve = Serve();
            bool handshake = scenario is not ("wrong-version" or "wrong-registration");
            var connected = await client.Tool("connect", new { framework = "winui", processId, windowHandle }, handshake);
            if (!handshake)
            {
                Assert.Equal("InvalidHandshake", connected.GetProperty("code").GetString());
                Assert.False(connected.TryGetProperty("targetId", out _));
                await serve;
                return;
            }
            Assert.Equal("winui-sdk", connected.GetProperty("mode").GetString());
            var targetId = connected.GetProperty("targetId").GetString();
            var other = await client.Tool("connect", new { }, success: false);
            Assert.Equal("AlreadyConnected", other.GetProperty("code").GetString());
            var tree = await client.Tool("get_visual_tree", new { targetId }, success: false);
            Assert.Equal("Unsupported", tree.GetProperty("code").GetString());
            var ping = await client.Tool("ping", new { targetId }, success: scenario == "current");
            await serve;
            if (scenario == "current")
            {
                Assert.Equal("winui-dispatcher", ping.GetProperty("probe").GetString());
                Assert.Equal(processId, ping.GetProperty("processId").GetInt32());
                Assert.Equal(windowHandle, ping.GetProperty("windowHandle").GetInt64());
                await client.Tool("disconnect", new { targetId });
            }
            else Assert.Equal("StaleTarget", ping.GetProperty("code").GetString());
            var expired = await client.Tool("ping", new { targetId }, success: false);
            Assert.Equal("StaleTarget", expired.GetProperty("code").GetString());
        }
        finally { window.Close(); }
    }
}
