using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("model")]
    [InlineData("classic")]
    [InlineData("unknown")]
    [InlineData("old-sdk")]
    [InlineData("mismatch")]
    [InlineData("leak")]
    [InlineData("wrong-field")]
    [InlineData("bad-index")]
    [InlineData("property-leak")]
    [InlineData("bad-path")]
    [InlineData("bad-source")]
    [InlineData("not-classic")]
    public async Task WinUiModelQueriesPreserveScopeAndRejectUnverifiedData(string scenario)
    {
        var window = CreateWindow();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await using var client = new Client();
            await client.Initialize();
            long windowHandle = new WindowInteropHelper(window).Handle.ToInt64();
            var session = Guid.NewGuid();
            using var pipe = AdvertiseSdk(windowHandle);
            async Task Serve()
            {
                await pipe.WaitForConnectionAsync(timeout.Token);
                Task<JsonElement> Next() => InspectionProtocol.ReadAsync<JsonElement>(pipe, timeout.Token);
                var registration = (await Next()).GetProperty("registration").GetGuid();
                if (scenario == "old-sdk")
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true
                    }, timeout.Token);
                else
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true, dataInspection = true
                    }, timeout.Token);
                var pick = await Next();
                Assert.Equal("selectElement", pick.GetProperty("method").GetString());
                await InspectionProtocol.WriteAsync(pipe, new
                    { version = 1, id = 2, registration, session, method = "selectElement", generation = 4 }, timeout.Token);
                var query = await Next();
                if (scenario == "old-sdk")
                {
                    Assert.Equal("ping", query.GetProperty("method").GetString());
                    await InspectionProtocol.WriteAsync(pipe, query, timeout.Token);
                    return;
                }
                Assert.Equal(4, query.GetProperty("generation").GetInt32());
                if (scenario is "model" or "bad-index" or "property-leak")
                {
                    Assert.Equal("viewModel", query.GetProperty("method").GetString());
                    Assert.Equal("Save", query.GetProperty("propertyName").GetString());
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 3, registration, session, method = "viewModel",
                        model = new
                        {
                            generation = 4, chain = new[]
                            {
                                new { type = "Button", name = "Test", local = "Unset", dataType = "Sample.Order",
                                    contextIndex = scenario == "bad-index" ? 1 : 0 }
                            },
                            properties = new[]
                            {
                                new { name = scenario == "property-leak" ? "Secret" : "Save", declaringType = "Sample.Order",
                                    propertyType = "ICommand", publicGetter = true, publicSetter = false, commandType = true }
                            },
                            propertiesTruncated = false
                        }
                    }, timeout.Token);
                    return;
                }
                Assert.Equal("binding", query.GetProperty("method").GetString());
                Assert.Equal("Text", query.GetProperty("propertyName").GetString());
                var facts = new Dictionary<string, object>
                {
                    ["generation"] = scenario == "mismatch" ? 5 : 4,
                    ["propertyName"] = scenario == "wrong-field" ? "Command" : "Text",
                    ["kind"] = scenario is "unknown" or "not-classic" ? "Unknown" : "Binding"
                };
                if (scenario != "unknown")
                {
                    facts["mode"] = "OneWay";
                    facts["path"] = scenario == "bad-path" ? "Secret[42]" : "Child.Amount";
                    facts["sourceKind"] = scenario == "bad-source" ? "Secret" : "DataContext";
                    facts["item"] = "SameAsContext";
                    facts["hasConverter"] = true;
                    if (scenario == "leak") facts["value"] = "Secret";
                }
                await InspectionProtocol.WriteAsync(pipe, new
                    { version = 1, id = 3, registration, session, method = "binding", binding = facts }, timeout.Token);
            }
            var server = Serve();
            var connection = await client.Tool("connect", new { framework = "winui", processId = Environment.ProcessId, windowHandle });
            var targetId = connection.GetProperty("targetId").GetString();
            var selection = await client.Tool("select_winui_field", new { targetId, sdkName = "Test" });
            var elementId = selection.GetProperty("elementId").GetString();
            var field = new { targetId, elementId, propertyName = "Text" };
            var model = new { targetId, elementId, propertyName = "Save" };
            if (scenario == "old-sdk")
            {
                Assert.Equal("Unsupported", (await client.Tool("get_bindings", field, false)).GetProperty("code").GetString());
                Assert.Equal("Unsupported", (await client.Tool("get_viewmodel", model, false)).GetProperty("code").GetString());
                await client.Tool("ping", new { targetId });
            }
            else
            {
                var capabilities = connection.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()).ToArray();
                Assert.Contains("viewModel", capabilities);
                Assert.Contains("bindings", capabilities);
                Assert.Equal("Unsupported", (await client.Tool("get_bindings",
                    new { targetId, elementId, propertyName = "Text", recursive = true }, false)).GetProperty("code").GetString());
                Assert.Equal("Unsupported", (await client.Tool("get_bindings",
                    new { targetId, elementId }, false)).GetProperty("code").GetString());
                Assert.Equal("StaleElement", (await client.Tool("get_viewmodel",
                    new { targetId, elementId = new string('1', 32) }, false)).GetProperty("code").GetString());
                bool valid = scenario is "model" or "classic" or "unknown";
                var output = scenario is "model" or "bad-index" or "property-leak"
                    ? await client.Tool("get_viewmodel", model, valid)
                    : await client.Tool("get_bindings", field, valid);
                Assert.DoesNotContain("Secret", output.GetRawText());
                if (!valid)
                {
                    Assert.False(output.TryGetProperty("binding", out _));
                    Assert.False(output.TryGetProperty("properties", out _));
                    Assert.Equal("StaleTarget", (await client.Tool("ping", new { targetId }, false)).GetProperty("code").GetString());
                }
                else
                {
                    Assert.Equal("sdk", output.GetProperty("source").GetString());
                    Assert.False(output.GetProperty("sourceEvaluated").GetBoolean());
                    if (scenario == "model")
                    {
                        var property = Assert.Single(output.GetProperty("properties").EnumerateArray());
                        Assert.True(property.GetProperty("commandType").GetBoolean());
                        Assert.Equal("Unset", output.GetProperty("chain")[0].GetProperty("local").GetString());
                    }
                    else
                    {
                        Assert.Equal(scenario == "classic" ? "Binding" : "Unknown", output.GetProperty("kind").GetString());
                        if (scenario == "classic") Assert.Equal("Child.Amount", output.GetProperty("path").GetString());
                    }
                }
            }
            await server;
        }
        finally { window.Close(); }
    }
}
