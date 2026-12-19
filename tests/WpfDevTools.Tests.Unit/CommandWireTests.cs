using System.Text.Json;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("old-sdk")]
    [InlineData("reply-lost")]
    [InlineData("extra-field")]
    [InlineData("wrong-type")]
    [InlineData("different-name")]
    [InlineData("wrong-generation")]
    [InlineData("wrong-scope")]
    [InlineData("success")]
    public Task ModelCommandsCheckTheSdkScopeAndReportAnUncertainEvaluation(string scenario) =>
        CheckCommandExchange(scenario, false);

    [WpfTheory]
    [InlineData("evaluate-only")]
    [InlineData("reply-lost")]
    [InlineData("extra-field")]
    [InlineData("wrong-type")]
    [InlineData("different-name")]
    [InlineData("wrong-generation")]
    [InlineData("wrong-state")]
    [InlineData("success")]
    public Task CommandInvocationRequiresCapabilityAndAnIntactReply(string scenario) =>
        CheckCommandExchange(scenario, true);

    private static async Task CheckCommandExchange(string scenario, bool execute)
    {
        string method = execute ? "executeCommand" : "evaluateCommands";
        bool available = execute && scenario != "evaluate-only";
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
                else if (available)
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true,
                        modelCommands = true, commandExecution = true
                    }, timeout.Token);
                else
                    await InspectionProtocol.WriteAsync(pipe, new
                    {
                        version = 1, id = 1, registration, session, method = "connect", namedElements = true, modelCommands = true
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
                Assert.Equal("listCommands", query.GetProperty("method").GetString());
                var evaluationId = Guid.NewGuid().ToString("N");
                var executionId = Guid.NewGuid().ToString("N");
                var row = new { name = scenario == "wrong-scope" ? "Secret" : "Save", declaringType = "Model",
                    propertyType = "ICommand", state = "NotEvaluated" };
                await InspectionProtocol.WriteAsync(pipe, new
                {
                    version = 1, id = 3, registration, session, method = "listCommands", generation = 4,
                    commandResult = available ? (object)new { commands = new[] { row }, evaluationId, executionId }
                        : new { commands = new[] { row }, evaluationId }
                }, timeout.Token);
                if (scenario == "wrong-scope") return;
                var next = await Next();
                if (scenario == "evaluate-only")
                {
                    Assert.Equal("ping", next.GetProperty("method").GetString());
                    await InspectionProtocol.WriteAsync(pipe, next, timeout.Token);
                    return;
                }
                Assert.Equal(method, next.GetProperty("method").GetString());
                if (scenario == "success")
                    Assert.False(next.GetProperty("command").TryGetProperty("parameter", out var arg) &&
                        arg.ValueKind != JsonValueKind.Null);
                var command = next.GetProperty("command");
                if (!execute) Assert.False(command.TryGetProperty("executionId", out _));
                Assert.Equal(execute ? executionId : evaluationId,
                    command.GetProperty(execute ? "executionId" : "evaluationId").GetString());
                if (scenario == "reply-lost") { pipe.Disconnect(); return; }
                var reply = new Dictionary<string, object>
                {
                    ["name"] = scenario == "different-name" ? "Secret" : "Save",
                    ["declaringType"] = scenario == "wrong-type" ? "Secret" : "Model",
                    ["propertyType"] = "ICommand", ["state"] = execute && scenario != "wrong-state" ? "Returned" : "Allowed"
                };
                if (scenario == "extra-field") reply["value"] = "Secret";
                await InspectionProtocol.WriteAsync(pipe, new
                {
                    version = 1, id = 4, registration, session, method,
                    generation = scenario == "wrong-generation" ? 5 : 4,
                    commandResult = new { commands = new[] { reply } }
                }, timeout.Token);
            }
            var server = Serve();
            var connection = await client.Tool("connect", new { framework = "winui", processId = Environment.ProcessId, windowHandle });
            var targetId = connection.GetProperty("targetId").GetString();
            var selection = await client.Tool("select_winui_field", new { targetId, sdkName = "Test" });
            var elementId = selection.GetProperty("elementId").GetString();
            var page = await client.Tool("get_commands", new { targetId, elementId, commandName = "Save" },
                scenario is not ("old-sdk" or "wrong-scope"));
            Assert.DoesNotContain("Secret", page.GetRawText());
            if (scenario == "success")
            {
                // A pre-Decimal SDK must not see this request. The original page stays usable for null.
                var parameter = new { @decimal = "12.30" };
                var rejected = execute
                    ? await client.Tool("execute_command", new { targetId, elementId, commandName = "Save",
                        executionId = page.GetProperty("executionId").GetString(), parameter }, false)
                    : await client.Tool("evaluate_commands", new { targetId, elementId, commandNames = new[] { "Save" },
                        evaluationId = page.GetProperty("evaluationId").GetString(), parameter }, false);
                Assert.Equal("Unsupported", rejected.GetProperty("code").GetString());
            }
            if (scenario == "old-sdk")
            {
                Assert.Equal("Unsupported", page.GetProperty("code").GetString());
                await client.Tool("ping", new { targetId });
            }
            else if (execute)
            {
                var executionId = available ? page.GetProperty("executionId").GetString() : Guid.NewGuid().ToString("N");
                var request = new { targetId, elementId, executionId, commandName = "Save" };
                var report = await client.Tool("execute_command", request, scenario == "success");
                Assert.DoesNotContain("Secret", report.GetRawText());
                if (scenario == "evaluate-only")
                {
                    Assert.Equal("Unsupported", report.GetProperty("code").GetString());
                    await client.Tool("ping", new { targetId });
                }
                else
                {
                    Assert.Equal("Unknown", report.GetProperty("effect").GetString());
                    if (scenario == "success") Assert.Equal("Returned", report.GetProperty("status").GetString());
                    else
                    {
                        Assert.Equal("ExecutionInterrupted", report.GetProperty("code").GetString());
                        var retry = await client.Tool("execute_command", request, false);
                        Assert.Equal("StaleTarget", retry.GetProperty("code").GetString());
                    }
                }
            }
            else if (scenario != "wrong-scope")
            {
                var request = new { targetId, elementId, evaluationId = page.GetProperty("evaluationId").GetString(),
                    commandNames = new[] { "Save" } };
                var report = await client.Tool("evaluate_commands", request, scenario == "success");
                Assert.DoesNotContain("Secret", report.GetRawText());
                if (scenario != "success")
                {
                    Assert.Equal("EvaluationInterrupted", report.GetProperty("code").GetString());
                    Assert.False(report.TryGetProperty("commands", out _));
                    var retry = await client.Tool("evaluate_commands", request, false);
                    Assert.Equal("StaleTarget", retry.GetProperty("code").GetString());
                }
            }
            await server;
        }
        finally { window.Close(); }
    }
}
