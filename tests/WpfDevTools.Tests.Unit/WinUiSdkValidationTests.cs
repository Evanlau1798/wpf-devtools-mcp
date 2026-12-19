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
                var registration = await ValidationSelection(endpoint, session, timeout.Token);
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
            if (valid)
            {
                var sample = await client.Tool("get_validation_errors", new { targetId, observe = true }, false);
                Assert.Equal("InvalidElement", sample.GetProperty("code").GetString());
            }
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

    private static async Task<Guid> ValidationSelection(NamedPipeServerStream endpoint, Guid session, CancellationToken token)
    {
        await endpoint.WaitForConnectionAsync(token);
        var connect = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, token);
        var registration = connect.GetProperty("registration").GetGuid();
        await InspectionProtocol.WriteAsync(endpoint, new
        {
            version = 1, id = 1, registration, session, method = "connect", customValidation = true
        }, token);
        var pick = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, token);
        Assert.Equal("selectField", pick.GetProperty("method").GetString());
        Assert.Equal("Amount", pick.GetProperty("validationKey").GetString());
        await InspectionProtocol.WriteAsync(endpoint, new
        {
            version = 1, id = 2, registration, session, method = "selectField", generation = 7
        }, token);
        return registration;
    }

    [WpfTheory]
    [InlineData("transient")]
    [InlineData("superseded")]
    [InlineData("backwards")]
    [InlineData("changed")]
    [InlineData("limit")]
    public async Task WinUiValidationObservationKeepsOneFieldGeneration(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(22));
            var token = timeout.Token;
            await using var client = new Client();
            await client.Initialize();
            var windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var processId = Environment.ProcessId;
            var session = Guid.NewGuid();
            using var endpoint = AdvertiseSdk(windowHandle);
            async Task Serve()
            {
                var registration = await ValidationSelection(endpoint, session, token);
                for (int i = 0; i < 6; i++)
                {
                    var read = await InspectionProtocol.ReadAsync<JsonElement>(endpoint, token);
                    Assert.Equal("validation", read.GetProperty("method").GetString());
                    Assert.Equal("Amount", read.GetProperty("validationKey").GetString());
                    Assert.Equal(7, read.GetProperty("generation").GetInt32());
                    int id = 3 + i;
                    if (i == 3 && scenario is "limit" or "superseded")
                    {
                        await InspectionProtocol.WriteAsync(endpoint, new
                        {
                            version = 1, id, registration, session, method = "validation",
                            error = scenario == "limit" ? "ValidationLimit" : "StaleElement"
                        }, token);
                        return;
                    }
                    int revision = i switch { 0 => 1, 1 or 2 => 2, 3 => scenario switch
                    {
                        "backwards" => 1, "changed" => 2, _ => 3
                    }, _ => 4 };
                    string state = i is 1 or 4 ? "Pending" : i == 3 && scenario == "transient" ? "Unobserved" : "Published";
                    int issueCount = i == 2 ? 1 : 0;
                    var errors = Enumerable.Range(1, issueCount).Select(n =>
                        new { id = n, rule = "Range", kind = "Field", fields = new[] { 0 } }).ToArray();
                    await InspectionProtocol.WriteAsync(endpoint, new
                    {
                        version = 1, id, registration, session, method = "validation",
                        validation = new { generation = 7, revision, state, registered = new[] { "Amount" }, errors }
                    }, token);
                    if (i == 3 && scenario != "transient") return;
                }
            }

            var serve = Serve();
            var result = await client.Tool("connect", new { framework = "winui", processId, windowHandle });
            var targetId = result.GetProperty("targetId").GetString();
            var selection = await client.Tool("select_winui_field", new { targetId, validationKey = "Amount" });
            var elementId = selection.GetProperty("elementId").GetString();
            var sample = await client.Tool("get_validation_errors", new { targetId, elementId, observe = true },
                scenario == "transient");
            if (scenario != "transient")
            {
                Assert.False(sample.TryGetProperty("samples", out _) || sample.TryGetProperty("current", out _));
                Assert.DoesNotContain("Range", sample.GetRawText());
                string expected = scenario switch
                {
                    "limit" => "ValidationLimit", "superseded" => "StaleElement", _ => "StaleTarget"
                };
                Assert.Equal(expected, sample.GetProperty("code").GetString());
            }
            else
            {
                Assert.Equal("field", sample.GetProperty("scope").GetString());
                Assert.Equal("sdk", sample.GetProperty("source").GetString());
                Assert.Equal("registeredTextBoxes", sample.GetProperty("coverage").GetString());
                Assert.Equal("Unobserved", sample.GetProperty("betweenSamples").GetString());
                Assert.False(sample.GetProperty("revalidated").GetBoolean());
                Assert.Equal(200, sample.GetProperty("intervalMs").GetInt32());
                var samples = sample.GetProperty("samples").EnumerateArray().ToArray();
                Assert.Equal(new[] { "Published","Pending","Published","Unobserved","Pending","Published" },
                    samples.Select(s => s.GetProperty("state").GetString()));
                Assert.Equal(new[] { 1, 2, 2, 3, 4, 4 }, samples.Select(s => s.GetProperty("revision").GetInt32()));
                Assert.Equal("Range", Assert.Single(samples[2].GetProperty("errors").EnumerateArray()).GetProperty("rule").GetString());
                Assert.All(samples, row => Assert.False(row.TryGetProperty("bindingIssues", out _)));
                Assert.Empty(sample.GetProperty("current").GetProperty("errors").EnumerateArray());
                Assert.True(samples[5].GetProperty("endMs").GetDouble() > samples[0].GetProperty("endMs").GetDouble());
            }
            await serve;
        }
        finally { window.Close(); }
    }
}
