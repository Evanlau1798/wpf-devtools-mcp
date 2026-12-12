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
    [InlineData("lost")]
    [InlineData("other-key")]
    [InlineData("switched-data")]
    [InlineData("mixed-payload")]
    [InlineData("wrong-index")]
    [InlineData("private-name")]
    [InlineData("StateLimit")]
    [InlineData("StatesUnavailable")]
    public async Task WinUiVisualStatesOnlyUseTheSelectedRootAndVerifiedGroup(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var client = new Client();
            await client.Initialize();
            var windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var processId = Environment.ProcessId;
            var session = Guid.NewGuid();
            using var endpoint = AdvertiseSdk(windowHandle);
            async Task Serve()
            {
                await endpoint.WaitForConnectionAsync(timeout.Token);
                var connect = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                var registration = connect.GetProperty("registration").GetGuid();
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 1, registration, session, method = "connect", visualStates = true
                }, timeout.Token);
                var pick = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("selectRoot", pick.GetProperty("method").GetString());
                Assert.Equal("Panel", pick.GetProperty("rootKey").GetString());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 2, registration, session, method = "selectRoot", generation = 7
                }, timeout.Token);
                var read = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("states", read.GetProperty("method").GetString());
                Assert.Equal("Panel", read.GetProperty("rootKey").GetString());
                Assert.Equal(7, read.GetProperty("generation").GetInt32());
                if (scenario == "lost")
                {
                    endpoint.Disconnect();
                    return;
                }
                if (scenario is "StateLimit" or "StatesUnavailable")
                {
                    await InspectionProtocol.WriteAsync(endpoint, new
                    {
                        version = 1, id = 3, registration, session, method = "states", error = scenario
                    }, timeout.Token);
                    return;
                }
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 3, registration, session, method = "states",
                    error = scenario == "mixed-payload" ? "StaleElement" : null,
                    stateGroups = new
                    {
                        generation = scenario == "switched-data" ? 8 : 7,
                        key = scenario == "other-key" ? "Other" : "Panel",
                        groups = new[] { new { name = "Mood", current = scenario == "wrong-index" ? 2 : 1,
                            states = new[]
                            {
                                new { name = "Bright", triggers = Array.Empty<bool?>() },
                                new { name = scenario == "private-name" ? "Private text" : "Dim",
                                    triggers = new bool?[] { false, true } }
                            } } }
                    }
                }, timeout.Token);
                if (scenario != "current") return;
                var clear = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("clearRoot", clear.GetProperty("method").GetString());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 4, registration, session, method = "clearRoot"
                }, timeout.Token);
            }
            var serve = Serve();
            var result = await client.Tool("connect", new { framework = "winui", processId, windowHandle });
            var targetId = result.GetProperty("targetId").GetString();
            Assert.Contains("visualStates", result.GetProperty("capabilities").EnumerateArray().Select(a => a.GetString()));
            var ambiguous = await client.Tool("select_winui_field", new
                { targetId, rootKey = "Panel", validationKey = "Panel" }, false);
            Assert.Equal("InvalidField", ambiguous.GetProperty("code").GetString());
            var selected = await client.Tool("select_winui_field", new { targetId, rootKey = "Panel" });
            var elementId = selected.GetProperty("elementId").GetString();
            var missing = await client.Tool("get_triggers", new { targetId, elementId = new string('1', 32) }, false);
            Assert.Equal("StaleElement", missing.GetProperty("code").GetString());
            bool valid = scenario == "current";
            var response = await client.Tool("get_triggers", new { targetId, elementId }, valid);
            if (valid)
            {
                Assert.Equal("winui", response.GetProperty("framework").GetString());
                Assert.Equal("sdk", response.GetProperty("source").GetString());
                Assert.False(response.TryGetProperty("triggers", out _));
                var group = Assert.Single(response.GetProperty("groups").EnumerateArray());
                Assert.Equal("Mood", group.GetProperty("name").GetString());
                var current = group.GetProperty("states")[group.GetProperty("current").GetInt32()];
                Assert.Equal("Dim", current.GetProperty("name").GetString());
                Assert.Equal(new[] { false, true }, current.GetProperty("triggers").EnumerateArray().Select(x => x.GetBoolean()));
                await client.Tool("select_winui_field", new { targetId, validationKey = "Amount" }, false);
                var stale = await client.Tool("get_triggers", new { targetId, elementId }, false);
                Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
                await client.Tool("disconnect", new { targetId });
            }
            else if (scenario is "StateLimit" or "StatesUnavailable")
            {
                Assert.Equal(scenario, response.GetProperty("code").GetString());
                Assert.False(response.TryGetProperty("groups", out _));
                await client.Tool("disconnect", new { targetId });
            }
            else
            {
                if (scenario == "lost") Assert.Equal("StaleTarget", response.GetProperty("code").GetString());
                Assert.False(response.TryGetProperty("groups", out _));
                Assert.DoesNotContain("Private", response.GetRawText());
                var stale = await client.Tool("ping", new { targetId }, false);
                Assert.Equal("StaleTarget", stale.GetProperty("code").GetString());
            }
            await serve;
        }
        finally { window.Close(); }
    }
}
