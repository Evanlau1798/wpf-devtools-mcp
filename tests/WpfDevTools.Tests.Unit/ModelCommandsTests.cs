using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private class CatalogBase
    {
        public ICommand Inherited => throw new InvalidOperationException("Hidden failure");
        public ICommand Duplicate => throw new InvalidOperationException();
    }

    private sealed class CommandRow : CatalogBase, ICommand
    {
        internal int Reads, Queries, Executions, Formats;
        internal Action? OnRead;
        internal Action? OnQuery;
        internal object? LastParameter;
        public object Unknown => throw new InvalidOperationException();
        public static ICommand Static => throw new InvalidOperationException();
        public ICommand this[int key] => throw new InvalidOperationException();
        public ICommand WriteOnly { set => throw new InvalidOperationException(); }
        public ICommand? Absent { get { Reads++; return null; } }
        public new CommandRow Duplicate => throw new InvalidOperationException();
        public ICommand Fail { get { Reads++; throw new InvalidOperationException("Hidden failure"); } }
        public CommandRow Save { get { Reads++; OnRead?.Invoke(); return this; } }
        public ICommand Submit { get { Reads++; return this; } }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter)
        {
            Queries++;
            OnQuery?.Invoke();
            LastParameter = parameter;
            if (parameter is "throw") throw new InvalidOperationException("Hidden failure");
            return parameter is 12;
        }
        public void Execute(object? parameter) => Executions++;
        public override string ToString() { Formats++; return "Hidden contents"; }
        internal (int, int, int, int) Counts => (Reads, Queries, Executions, Formats);
    }

    private sealed class LargeCatalog : Control
    {
        internal int Reads;
        public ICommand? ZSave { get { Reads++; return null; } }
    }

    [WpfFact]
    public async Task ModelCommandsFilterBeforeLimitingAndRejectApplicationArgumentsOutsideThePage()
    {
        var row = new LargeCatalog();
        await WithPropertyTarget(new StackPanel { DataContext = row }, async (client, targetId, elementId) =>
        {
            var model = await client.Tool("get_viewmodel", new { targetId, elementId });
            Assert.True(model.GetProperty("propertiesTruncated").GetBoolean());
            var page = await client.Tool("get_commands", new { targetId, elementId });
            Assert.Equal("ZSave", Assert.Single(page.GetProperty("commands").EnumerateArray()).GetProperty("name").GetString());
            var evaluationId = page.GetProperty("evaluationId").GetString();
            foreach (object request in new object[]
            {
                new { targetId, elementId, evaluationId, commandNames = Array.Empty<string>() },
                new { targetId, elementId, evaluationId, commandNames = new[] { "ZSave", "ZSave" } },
                new { targetId, elementId, evaluationId, commandNames = new[] { "ZSave" }, parameter = new { value = 1 } }
            })
            {
                var invalid = await client.Tool("evaluate_commands", request, false);
                Assert.Equal("InvalidCommandRequest", invalid.GetProperty("code").GetString());
            }
            var response = await client.Tool("evaluate_commands", new { targetId, elementId, evaluationId,
                commandNames = new[] { "ZSave", "Unlisted" } }, false);
            Assert.Equal("CommandNotListed", response.GetProperty("code").GetString());
            Assert.Equal(0, row.Reads);
        });
    }

    [Fact]
    public async Task ModelCommandsDeclareActiveEvaluationToTheHost()
    {
        await using var client = new Client();
        await client.Initialize();
        var listing = await client.Invoke("tools/list", new { });
        var tools = listing.GetProperty("tools").EnumerateArray();
        JsonElement Hints(string name) => tools.Single(x => x.GetProperty("name").GetString() == name)
            .GetProperty("annotations");
        Assert.True(Hints("get_commands").GetProperty("readOnlyHint").GetBoolean());
        var active = Hints("evaluate_commands");
        Assert.False(active.TryGetProperty("readOnlyHint", out var readOnly) && readOnly.GetBoolean());
        Assert.False(active.TryGetProperty("idempotentHint", out var repeat) && repeat.GetBoolean());
        Assert.False(active.TryGetProperty("openWorldHint", out var closed) && !closed.GetBoolean());
        Assert.False(active.TryGetProperty("destructiveHint", out var safe) && !safe.GetBoolean());
    }

    [WpfFact]
    public async Task ModelCommandsIncludeUnboundMembersAndKeepPagesPassive()
    {
        var row = new CommandRow();
        await WithPropertyTarget(new StackPanel { DataContext = row }, async (client, targetId, elementId) =>
        {
            var first = await client.Tool("get_commands", new { targetId, elementId, pageSize = 2 });
            Assert.False(first.GetProperty("sourceEvaluated").GetBoolean());
            Assert.Equal(2, first.GetProperty("nextOffset").GetInt32());
            var second = await client.Tool("get_commands", new { targetId, elementId, offset = 2 });
            Assert.False(second.TryGetProperty("nextOffset", out var more) && more.ValueKind != JsonValueKind.Null);
            var all = new[] { first, second }.SelectMany(p => p.GetProperty("commands").EnumerateArray()).ToArray();
            Assert.Equal(new[] { "Absent", "Duplicate", "Duplicate", "Fail", "Inherited", "Save", "Submit" },
                all.Select(e => e.GetProperty("name").GetString()));
            Assert.NotEqual(all[1].GetProperty("declaringType").GetString(), all[2].GetProperty("declaringType").GetString());
            Assert.All(all, item => Assert.Equal("NotEvaluated", item.GetProperty("state").GetString()));
            Assert.Equal((0, 0, 0, 0), row.Counts);
            var invalid = await client.Tool("evaluate_commands", new { targetId, elementId,
                evaluationId = first.GetProperty("evaluationId").GetString(), commandNames = new[] { "Absent" } }, false);
            Assert.Equal("StaleEvaluation", invalid.GetProperty("code").GetString());
            var duplicate = await client.Tool("evaluate_commands", new { targetId, elementId,
                evaluationId = second.GetProperty("evaluationId").GetString(), commandNames = new[] { "Submit", "Duplicate" } }, false);
            Assert.Equal("AmbiguousCommand", duplicate.GetProperty("code").GetString());
            Assert.Equal((0, 0, 0, 0), row.Counts);
        });
    }

    [WpfFact]
    public async Task ModelCommandsEvaluateExplicitMembersAtMostOnceAndNeverExecute()
    {
        var row = new CommandRow();
        await WithPropertyTarget(new StackPanel { DataContext = row }, async (client, targetId, elementId) =>
        {
            var page = await client.Tool("get_commands", new { targetId, elementId });
            var evaluationId = page.GetProperty("evaluationId").GetString();
            var request = new { targetId, elementId, evaluationId,
                commandNames = new[] { "Save", "Absent", "Fail", "Submit" }, parameter = 12 };
            var result = await client.Tool("evaluate_commands", request);
            Assert.DoesNotContain("Hidden", result.GetRawText());
            Assert.Equal(new[] { "Allowed", "Null", "GetterFailed", "Allowed" },
                result.GetProperty("commands").EnumerateArray().Select(e => e.GetProperty("state").GetString()));
            Assert.Equal(12, Assert.IsType<int>(row.LastParameter));
            var retry = await client.Tool("evaluate_commands", request, false);
            Assert.Equal("StaleEvaluation", retry.GetProperty("code").GetString());
            Assert.Equal((4, 2, 0, 0), row.Counts);
            foreach (var parameter in new[] { null, "throw", "12" })
            {
                var single = await client.Tool("get_commands", new { targetId, elementId, commandName = "Save" });
                var response = await client.Tool("evaluate_commands", new
                {
                    targetId, elementId, evaluationId = single.GetProperty("evaluationId").GetString(),
                    commandNames = new[] { "Save" }, parameter
                });
                Assert.DoesNotContain("Hidden", response.GetRawText());
                Assert.Equal(parameter == "throw" ? "CanExecuteFailed" : "Denied",
                    Assert.Single(response.GetProperty("commands").EnumerateArray()).GetProperty("state").GetString());
            }
            Assert.Equal((7, 5, 0, 0), row.Counts);
        });
    }

    [WpfTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModelCommandsStopAtAReentrantContextChange(bool onGetter)
    {
        var row = new CommandRow();
        var next = new CommandRow();
        var panel = new StackPanel { DataContext = row };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            void Replace() => panel.DataContext = next;
            if (onGetter) row.OnRead = Replace;
            else row.OnQuery = Replace;
            var page = await client.Tool("get_commands", new { targetId, elementId });
            var result = await client.Tool("evaluate_commands", new { targetId, elementId,
                evaluationId = page.GetProperty("evaluationId").GetString(), commandNames = new[] { "Save", "Submit" } }, false);
            Assert.Equal("EvaluationInterrupted", result.GetProperty("code").GetString());
            Assert.False(result.TryGetProperty("commands", out _));
            Assert.Equal((1, onGetter ? 0 : 1, 0, 0), row.Counts);
            Assert.Equal((0, 0, 0, 0), next.Counts);
        });
    }
}
