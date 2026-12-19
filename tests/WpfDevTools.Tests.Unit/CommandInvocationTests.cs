using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class Submission
    {
        internal int Reads, Checked, Started, Saved;
        internal object? Argument;
        internal Action? DuringCheck;
        internal Action? DuringExecute;

        public ICommand Save
        {
            get
            {
                Reads++;
                return new Work(this);
            }
        }

        private sealed class Work(Submission owner) : ICommand
        {
            private bool granted;
            public event EventHandler? CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object? parameter)
            {
                owner.Checked++;
                owner.DuringCheck?.Invoke();
                owner.Argument = parameter;
                if (parameter is "query") throw new InvalidOperationException("Private condition");
                return granted = parameter is not ("deny" or null);
            }
            public void Execute(object? parameter)
            {
                owner.Started++;
                if (!granted || !ReferenceEquals(parameter, owner.Argument))
                    throw new InvalidOperationException("Wrong command or parameter.");
                owner.Saved++;
                owner.DuringExecute?.Invoke();
                if (parameter is "partial") throw new InvalidOperationException("Private data");
            }
        }
    }

    [WpfFact]
    public async Task DecimalCommandRetainsScaleAndUsesOneBoxForCheckAndInvocation()
    {
        var row = new Submission();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string commandName = "Save";
            var parameter = new { @decimal = "12.30" };
            var page = await client.Tool("get_commands", new { targetId, elementId, commandName });
            var evaluation = new { targetId, elementId, evaluationId = page.GetProperty("evaluationId").GetString(),
                commandNames = new[] { commandName }, parameter };
            var response = await client.Tool("evaluate_commands", evaluation);
            Assert.Equal("Allowed", Assert.Single(response.GetProperty("commands").EnumerateArray()).GetProperty("state").GetString());
            Assert.Equal(decimal.GetBits(12.30m), decimal.GetBits(Assert.IsType<decimal>(row.Argument)));
            Assert.Equal((1, 1, 0), (row.Reads, row.Checked, row.Started));
            var used = await client.Tool("evaluate_commands", evaluation, false);
            Assert.Equal("StaleEvaluation", used.GetProperty("code").GetString());

            page = await client.Tool("get_commands", new { targetId, elementId, commandName });
            var executionId = page.GetProperty("executionId").GetString();
            foreach (object invalid in new object[] { 12.3, new { @decimal = "12.3e0" }, new { @decimal = "12.30", extra = 1 } })
            {
                var error = await client.Tool("execute_command", new { targetId, elementId, executionId, commandName,
                    parameter = invalid }, false);
                Assert.Equal("InvalidCommandRequest", error.GetProperty("code").GetString());
            }
            Assert.Equal((1, 1, 0), (row.Reads, row.Checked, row.Started));
            var action = new { targetId, elementId, executionId, commandName, parameter };
            var result = await client.Tool("execute_command", action);
            Assert.Equal("Returned", result.GetProperty("status").GetString());
            Assert.Equal("Unknown", result.GetProperty("effect").GetString());
            Assert.Equal(decimal.GetBits(12.30m), decimal.GetBits(Assert.IsType<decimal>(row.Argument)));
            Assert.DoesNotContain("12.30", result.GetRawText());
            var retry = await client.Tool("execute_command", action, false);
            Assert.Equal("StaleExecution", retry.GetProperty("code").GetString());
            Assert.Equal((2, 2, 1, 1), (row.Reads, row.Checked, row.Started, row.Saved));
        });
    }

    [Theory]
    [InlineData("{\"decimal\":\"12.300\"}", "12.300")]
    [InlineData("{\"decimal\":\"-0.00\"}", "-0.00")]
    [InlineData("{\"decimal\":\"79228162514264337593543950335\"}", "79228162514264337593543950335")]
    [InlineData("{\"decimal\":\"79228162514264337593543950336\"}", null)]
    [InlineData("{\"decimal\":\"0.00000000000000000000000000001\"}", null)]
    [InlineData("{\"decimal\":\"12.30\",\"decimal\":\"99\"}", null)]
    [InlineData("{\"decimal\":\"012.3\"}", null)]
    [InlineData("{\"decimal\":12.30}", null)]
    [InlineData("{\"Decimal\":\"12.30\"}", null)]
    public void DecimalCommandAcceptsOnlyOneExactTag(string json, string? expected)
    {
        using var document = JsonDocument.Parse(json);
        var query = new CommandQuery("Save", Parameter: document.RootElement, ExecutionId: Guid.NewGuid().ToString("N"));
        Assert.Equal(expected != null, query.Valid("executeCommand"));
        if (expected != null)
            Assert.Equal(expected, ModelDecimal.Format(Assert.IsType<decimal>(query.Argument())));
    }

    [Fact]
    public void CommandInvocationOffersADistinctSingleMemberOperation()
    {
        var service = new ModelCommands();
        var row = new Submission();
        CommandReport List(string? name) => service.Inspect("field", row, new(name), () => true,
            static (command, parameter) => command.CanExecute(parameter));
        static JsonElement Json(CommandReport report) => JsonSerializer.SerializeToElement(report, PipeFrame.Options);
        var general = Json(List(null));
        Assert.False(general.TryGetProperty("executionId", out var key) && key.ValueKind == JsonValueKind.String);
        var exact = Json(List("Save"));
        Assert.True(exact.TryGetProperty("executionId", out key));
        Assert.True(CommandQuery.Id(key.GetString()));
        Assert.NotEqual(exact.GetProperty("evaluationId").GetString(), key.GetString());
        Assert.Equal(0, row.Reads);
        Assert.False(InspectionProtocol.IsPassiveRead("executeCommand"));
        Assert.True(InspectionProtocol.SupportsAttach("executeCommand"));
    }

    [Theory]
    [InlineData("yes", "Returned", 1)]
    [InlineData("partial", "ExecuteThrew", 1)]
    [InlineData("deny", "Denied", 0)]
    [InlineData("query", "CanExecuteFailed", 0)]
    public void CommandInvocationChecksAndUsesAnIdenticalCommandAndArgument(string parameter, string expected, int count)
    {
        var service = new ModelCommands();
        var row = new Submission();
        CommandReport Run(CommandQuery request) => service.Inspect("same", row, request, () => true,
            static (command, value) => command.CanExecute(value), static (command, value) => command.Execute(value));
        var exact = JsonSerializer.SerializeToElement(Run(new("Save")), PipeFrame.Options);
        Assert.True(exact.TryGetProperty("executionId", out var id));
        var query = JsonSerializer.SerializeToElement(new { executionId = id.GetString(), commandName = "Save", parameter })
            .Deserialize<CommandQuery>(PipeFrame.Options)!;
        Assert.True(query.Valid("executeCommand"));
        Assert.False(query.Valid("evaluateCommands"));
        var result = Run(query);
        Assert.True(result.Valid(query));
        Assert.Equal(expected, Assert.Single(result.Commands!).State);
        Assert.Equal("StaleExecution", Run(query).Error);
        Assert.Equal((1, 1, count, count), (row.Reads, row.Checked, row.Started, row.Saved));
    }

    [Fact]
    public void CommandInvocationDoesNotChangeThePassiveWireShapeOrGrantImplicitExecution()
    {
        var page = new CommandQuery("Save");
        Assert.DoesNotContain("executionId", JsonSerializer.Serialize(page, PipeFrame.Options));
        var key = Guid.NewGuid().ToString("N");
        var action = JsonSerializer.SerializeToElement(new { commandName = "Save", executionId = key })
            .Deserialize<CommandQuery>(PipeFrame.Options)!;
        Assert.True(action.Valid("executeCommand"));
        Assert.False(action.Valid("listCommands"));
        Assert.False((action with { CommandNames = ["Save"] }).Valid("executeCommand"));
        Assert.False((action with { EvaluationId = key }).Valid("executeCommand"));
        Assert.False((action with { Offset = 1 }).Valid("executeCommand"));
        Assert.False((action with { Parameter = JsonSerializer.SerializeToElement(new { }) }).Valid("executeCommand"));
        var request = new WinUiMessage(1, 2, Guid.NewGuid(), Guid.NewGuid(), "executeCommand",
            Generation: 3, Command: action);
        Assert.False(request.ValidRequest(false, elementsAvailable: true, commandsAvailable: true));
        Assert.False(new CommandReport(Commands: [new("Save", "Row", "ICommand", "Allowed")]).Valid(action));
        var report = new CommandReport(Commands: [new("Save", "Row", "ICommand", "Returned")]);
        Assert.True(report.Valid(action));
        Assert.False(report.Valid(page));
        Assert.DoesNotContain("executionId", JsonSerializer.Serialize(report, PipeFrame.Options));
    }

    [Fact]
    public async Task CommandInvocationIsASeparateSideEffectingTool()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        var invoke = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == "execute_command");
        var schema = invoke.GetProperty("inputSchema");
        var keys = schema.GetProperty("required").EnumerateArray().Select(k => k.GetString()).ToArray();
        Assert.Contains("elementId", keys);
        Assert.Contains("targetId", keys);
        Assert.Contains("commandName", keys);
        Assert.Contains("executionId", keys);
        var hints = invoke.GetProperty("annotations");
        Assert.False(hints.TryGetProperty("readOnlyHint", out var readOnly) && readOnly.GetBoolean());
        Assert.False(hints.TryGetProperty("idempotentHint", out var idempotent) && idempotent.GetBoolean());
        Assert.False(hints.TryGetProperty("destructiveHint", out var destructive) && !destructive.GetBoolean());
        Assert.False(hints.TryGetProperty("openWorldHint", out var open) && !open.GetBoolean());
    }

    [WpfTheory]
    [InlineData("allow", "Returned", 1)]
    [InlineData("deny", "Denied", 0)]
    [InlineData("query", "CanExecuteFailed", 0)]
    [InlineData("partial", "ExecuteThrew", 1)]
    [InlineData(null, "Denied", 0)]
    public async Task CommandInvocationConsumesOneAttemptAndDoesNotInferSuccess(string? parameter, string expected, int calls)
    {
        var row = new Submission();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string commandName = "Save";
            var page = await client.Tool("get_commands", new { targetId, elementId, commandName });
            Assert.Equal(0, row.Reads);
            var token = page.GetProperty("executionId").GetString();
            var request = new { targetId, elementId, commandName, executionId = token, parameter };
            var result = await client.Tool("execute_command", request, expected == "Returned");
            Assert.DoesNotContain("Private", result.GetRawText());
            Assert.Equal(expected, result.GetProperty("status").GetString());
            Assert.Equal(calls == 0 ? "NotStarted" : "Unknown", result.GetProperty("effect").GetString());
            Assert.Equal((1, 1, calls, calls), (row.Reads, row.Checked, row.Started, row.Saved));
            var retry = await client.Tool("execute_command", request, false);
            Assert.Equal("StaleExecution", retry.GetProperty("code").GetString());
            Assert.Equal((1, 1, calls, calls), (row.Reads, row.Checked, row.Started, row.Saved));
        });
    }

    [WpfFact]
    public async Task CommandInvocationDoesNotRunConcurrentRequestsTwice()
    {
        var row = new Submission();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string commandName = "Save";
            var page = await client.Tool("get_commands", new { targetId, elementId, commandName });
            var request = new { targetId, elementId, commandName,
                executionId = page.GetProperty("executionId").GetString(), parameter = 12 };
            var both = await client.Duplicate("execute_command", request);
            Assert.Equal("Returned", Assert.Single(both, x => x.GetProperty("success").GetBoolean())
                .GetProperty("status").GetString());
            var denied = Assert.Single(both, x => !x.GetProperty("success").GetBoolean());
            Assert.True(denied.GetProperty("code").GetString() is "Busy" or "StaleExecution");
            Assert.Equal((1, 1, 1, 1), (row.Reads, row.Checked, row.Started, row.Saved));
        });
    }

    [WpfTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandInvocationDistinguishesRowChangesDuringCheckAndAfterExecution(bool after)
    {
        var row = new Submission();
        var other = new Submission();
        var panel = new StackPanel { DataContext = row };
        void Change() => panel.DataContext = other;
        if (after) row.DuringExecute = Change;
        else row.DuringCheck = Change;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string commandName = "Save";
            var page = await client.Tool("get_commands", new { targetId, elementId, commandName });
            var request = new { targetId, elementId, commandName, executionId = page.GetProperty("executionId").GetString(),
                parameter = 42 };
            var result = await client.Tool("execute_command", request, after);
            Assert.Equal(after ? "Returned" : "CheckInterrupted", result.GetProperty("status").GetString());
            Assert.Equal(after ? "Unknown" : "NotStarted", result.GetProperty("effect").GetString());
            Assert.Equal(after ? 1 : 0, row.Saved);
            Assert.Equal(0, other.Reads);
            Assert.Same(other, panel.DataContext);
        });
    }
}
