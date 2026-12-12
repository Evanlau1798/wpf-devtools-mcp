using System.Windows.Controls;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfTheory]
    [InlineData("switch-back")]
    [InlineData("revoked-before")]
    [InlineData("revoked-in-getter")]
    [InlineData("revoked-in-query")]
    [InlineData("close")]
    [InlineData("cancel")]
    public Task ModelCommandsRecheckLiveScopeBetweenApplicationCalls(string scenario) =>
        CheckRevocation(scenario, false);

    [WpfTheory]
    [InlineData("switch-back")]
    [InlineData("revoked-before")]
    [InlineData("revoked-in-getter")]
    [InlineData("revoked-in-query")]
    [InlineData("close")]
    [InlineData("cancel")]
    public Task CommandInvocationRechecksLiveScopeBetweenApplicationCalls(string scenario) =>
        CheckRevocation(scenario, true);

    private static async Task CheckRevocation(string scenario, bool execute)
    {
        var window = CreateWindow();
        var row = new CommandRow();
        var field = new TextBlock { Text = "Example", DataContext = row };
        var scope = new WindowInspection(window);
        bool live = true;
        using var source = new CancellationTokenSource();
        try
        {
            window.Content = field;
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(field.IsLoaded);
            var id = Assert.Single(scope.VisualTree(null, new(Filter: "TextBlock"), default).Page!.Nodes).ElementId!;
            var listing = scope.InspectCommands(id, new(execute ? "Save" : null), () => live, source.Token);
            Assert.Null(listing.Error);
            Assert.NotNull(listing.EvaluationId);
            switch (scenario)
            {
                case "switch-back": field.DataContext = new CommandRow(); field.DataContext = row; break;
                case "revoked-before": live = false; break;
                case "revoked-in-getter": row.OnRead = () => live = false; break;
                case "revoked-in-query": row.OnQuery = () => live = false; break;
                case "close": row.OnRead = window.Close; break;
                case "cancel": row.OnRead = source.Cancel; break;
            }
            var query = execute ? new CommandQuery("Save", ExecutionId: listing.ExecutionId)
                : new CommandQuery(EvaluationId: listing.EvaluationId, CommandNames: ["Save", "Submit"]);
            var reply = scope.InspectCommands(id, query, () => live, source.Token);
            if (!execute) Assert.Null(reply.Commands);
            if (scenario is "switch-back" or "revoked-before")
            {
                Assert.Equal("StaleElement", reply.Error);
                Assert.Equal((0, 0, 0, 0), row.Counts);
            }
            else
            {
                if (execute) Assert.Equal("CheckInterrupted", Assert.Single(reply.Commands!).State);
                else Assert.Equal("EvaluationInterrupted", reply.Error);
                Assert.Equal((1, scenario == "revoked-in-query" ? 1 : 0, 0, 0), row.Counts);
            }
            var before = row.Counts;
            var stale = scope.InspectCommands(id, query, () => true, default);
            Assert.NotNull(stale.Error);
            Assert.Equal(before, row.Counts);
        }
        finally
        {
            scope.EndCommands();
            if (window.IsLoaded) window.Close();
        }
    }
}
