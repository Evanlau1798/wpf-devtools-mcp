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
    [InlineData("other-key")]
    [InlineData("switched-data")]
    [InlineData("invalid-issue")]
    [InlineData("leaked-field")]
    [InlineData("mixed-payload")]
    public async Task WinUiSdkValidationIsScopedToTheCurrentSelection(string scenario)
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
                    version = 1, id = 1, registration, session, method = "connect", customValidation = true
                }, timeout.Token);
                var pick = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("selectField", pick.GetProperty("method").GetString());
                Assert.Equal("Amount", pick.GetProperty("validationKey").GetString());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 2, registration, session, method = "selectField", generation = 7
                }, timeout.Token);
                var read = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, timeout.Token);
                Assert.Equal("validation", read.GetProperty("method").GetString());
                Assert.Equal("Amount", read.GetProperty("validationKey").GetString());
                Assert.Equal(7, read.GetProperty("generation").GetInt32());
                await InspectionProtocol.WriteAsync(endpoint, new
                {
                    version = 1, id = 3, registration, session, method = "validation",
                    error = scenario == "mixed-payload" ? "StaleElement" : null,
                    validation = new
                    {
                        generation = scenario == "switched-data" ? 8 : 7, revision = 3, state = "Published",
                        registered = scenario == "leaked-field" ? new[] { "Amount", "Other" } :
                            new[] { scenario == "other-key" ? "Other" : "Amount" },
                        errors = new[] { new { id = 1, rule = scenario == "invalid-issue" ? "Private123" : "Range",
                            kind = "Field", fields = new[] { 0 } } }
                    }
                }, timeout.Token);
            }
            var serve = Serve();
            var result = await client.Tool("connect", new { framework = "winui", processId, windowHandle });
            var targetId = result.GetProperty("targetId").GetString();
            Assert.Contains("customValidation", result.GetProperty("capabilities").EnumerateArray().Select(a => a.GetString()));
            var ambiguous = await client.Tool("select_winui_field", new
                { targetId, validationKey = "Amount", name = "Field", automationId = "Name" }, false);
            Assert.Equal("InvalidField", ambiguous.GetProperty("code").GetString());
            var missing = await client.Tool("get_validation_errors", new { targetId, elementId = new string('1', 32) }, false);
            Assert.Equal("StaleElement", missing.GetProperty("code").GetString());
            var selection = await client.Tool("select_winui_field", new { targetId, validationKey = "Amount" });
            var elementId = selection.GetProperty("elementId").GetString();
            bool valid = scenario == "current";
            var response = await client.Tool("get_validation_errors", new { targetId, elementId }, valid);
            await serve;
            if (valid)
            {
                Assert.Equal("field", response.GetProperty("scope").GetString());
                Assert.Equal("Published", response.GetProperty("state").GetString());
                Assert.Equal("Range", Assert.Single(response.GetProperty("errors").EnumerateArray()).GetProperty("rule").GetString());
                await client.Tool("disconnect", new { targetId });
            }
            else
            {
                Assert.False(response.TryGetProperty("errors", out _));
                Assert.DoesNotContain("Private123", response.GetRawText());
                var stale = await client.Tool("ping", new { targetId }, false);
                Assert.Equal("StaleTarget", stale.GetProperty("code").GetString());
            }
        }
        finally { window.Close(); }
    }
}
