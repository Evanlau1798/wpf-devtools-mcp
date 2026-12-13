using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("normal")]
    [InlineData("legacy")]
    [InlineData("wrong-generation")]
    [InlineData("wrong-duration")]
    [InlineData("wrong-status")]
    [InlineData("extra-payload")]
    [InlineData("unsupported-status")]
    [InlineData("lost")]
    public async Task WinUiHighlightChecksCapabilityAndSelectedInstance(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var client = new Client();
            await client.Initialize();
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var session = Guid.NewGuid();
            using var endpoint = AdvertiseSdk(windowHandle);
            async Task Serve()
            {
                await endpoint.WaitForConnectionAsync(timeout.Token);
                Task<JsonElement> Next() => InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                var hello = await Next();
                var registration = hello.GetProperty("registration").GetGuid();
                if (scenario == "legacy")
                {
                    await InspectionProtocol.WriteAsync(endpoint, new
                        { version = 1, id = 1, registration, session, method = "connect" }, timeout.Token);
                    var ping = await Next();
                    Assert.Equal("ping", ping.GetProperty("method").GetString());
                    await InspectionProtocol.WriteAsync(endpoint, ping, timeout.Token);
                    return;
                }
                await InspectionProtocol.WriteAsync(endpoint, new
                    { version = 1, id = 1, registration, session, method = "connect", namedElements = true }, timeout.Token);
                var pick = await Next();
                Assert.Equal("selectElement", pick.GetProperty("method").GetString());
                Assert.Equal("_按鈕1", pick.GetProperty("sdkName").GetString());
                await InspectionProtocol.WriteAsync(endpoint, new
                    { version = 1, id = 2, registration, session, method = "selectElement", generation = 12 }, timeout.Token);
                var add = await Next();
                Assert.Equal("highlight", add.GetProperty("method").GetString());
                Assert.Equal(2000, add.GetProperty("duration").GetInt32());
                Assert.Equal(12, add.GetProperty("generation").GetInt64());
                if (scenario == "lost") { endpoint.Disconnect(); return; }
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 3, registration, session, method = "highlight",
                    generation = scenario == "wrong-generation" ? 13 : 12,
                    duration = scenario == "wrong-duration" ? 1900 : 2000,
                    status = scenario switch
                    {
                        "wrong-status" => "Cleared",
                        "unsupported-status" => "Private content",
                        _ => "Added"
                    },
                    error = scenario == "extra-payload" ? "StaleElement" : null
                }, timeout.Token);
                if (scenario != "normal") return;
                var cancel = await Next();
                Assert.Equal("highlight", cancel.GetProperty("method").GetString());
                Assert.Equal(0, cancel.GetProperty("duration").GetInt32());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 4, registration, session, method = "highlight",
                    generation = 12, duration = 0, status = "Cleared"
                }, timeout.Token);
                var clear = await Next();
                Assert.Equal("clearElement", clear.GetProperty("method").GetString());
                await InspectionProtocol.WriteAsync(endpoint, clear, timeout.Token);
            }
            var serving = Serve();
            var connected = await client.Tool("connect", new { framework = "winui", processId = Environment.ProcessId, windowHandle });
            var targetId = connected.GetProperty("targetId").GetString();
            var capabilities = connected.GetProperty("capabilities").EnumerateArray().Select(v => v.GetString()).ToArray();
            Assert.Equal(scenario != "legacy", capabilities.Contains("highlightElement"));
            var selection = await client.Tool("select_winui_field", new { targetId, sdkName = "_按鈕1" }, scenario != "legacy");
            if (scenario == "legacy")
            {
                Assert.Equal("Unsupported", selection.GetProperty("code").GetString());
                Assert.DoesNotContain("logicalTree", capabilities);
                var tree = await client.Tool("get_logical_tree", new { targetId }, false);
                Assert.Equal("Unsupported", tree.GetProperty("code").GetString());
                Assert.Contains("logicalTree", tree.GetProperty("next").GetString());
                var denied = await client.Tool("highlight_element", new { targetId, elementId = new string('1', 32) }, false);
                Assert.Equal("Unsupported", denied.GetProperty("code").GetString());
                await client.Tool("ping", new { targetId });
            }
            else
            {
                var elementId = selection.GetProperty("elementId").GetString();
                foreach (int duration in new[] { -1, 30001 })
                {
                    var bad = await client.Tool("highlight_element", new { targetId, elementId, duration }, false);
                    Assert.Equal("InvalidDuration", bad.GetProperty("code").GetString());
                }
                var add = await client.Tool("highlight_element", new { targetId, elementId }, scenario == "normal");
                if (scenario == "normal")
                {
                    Assert.Equal("Added", add.GetProperty("status").GetString());
                    Assert.Equal("sdk", add.GetProperty("source").GetString());
                    var clear = await client.Tool("highlight_element", new { targetId, elementId, duration = 0 });
                    Assert.Equal("Cleared", clear.GetProperty("status").GetString());
                    foreach (var args in new object[]
                    {
                        new { targetId, sdkName = "Name", rootKey = "Panel" },
                        new { targetId, sdkName = "Name", validationKey = "Box" },
                        new { targetId, sdkName = "Name", name = "Name", automationId = "Id" },
                        new { targetId, sdkName = "not a name" }
                    })
                    {
                        var bad = await client.Tool("select_winui_field", args, false);
                        Assert.Equal("InvalidField", bad.GetProperty("code").GetString());
                    }
                    var stale = await client.Tool("highlight_element", new { targetId, elementId }, false);
                    Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
                }
                else
                {
                    Assert.DoesNotContain("Private", add.GetRawText());
                    Assert.False(add.TryGetProperty("status", out _));
                    var stale = await client.Tool("ping", new { targetId }, false);
                    Assert.Equal("StaleTarget", stale.GetProperty("code").GetString());
                }
            }
            await serving;
        }
        finally { window.Close(); }
    }
}
