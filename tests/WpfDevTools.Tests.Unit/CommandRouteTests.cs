using System.Windows.Controls;
using System.Windows.Input;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class RoutedRow
    {
        internal readonly RoutedCommand Command = new();
        public ICommand Save => Command;
    }

    [WpfFact]
    public void ModelCommandsDoNotUseGlobalFocusAsTheRoutedTarget()
    {
        var commands = new ModelCommands();
        var model = new RoutedRow();
        var selected = new Button { DataContext = model };
        int calls = 0;
        selected.CommandBindings.Add(new CommandBinding(model.Command, (_, _) => throw new InvalidOperationException(),
            (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, selected)) calls++;
                e.CanExecute = true;
                e.Handled = true;
            }));
        Assert.NotSame(selected, Keyboard.FocusedElement);
        bool Query(ICommand command, object? argument) => WindowInspection.QueryCommand(selected, command, argument);
        var page = commands.Inspect("one", model, new(), () => true, Query);
        var report = commands.Inspect("one", model, new(EvaluationId: page.EvaluationId,
            CommandNames: ["Save"]), () => true, Query);
        Assert.Equal(1, calls);
        Assert.Equal("Allowed", Assert.Single(report.Commands!).State);
    }

    [WpfFact]
    public async Task ModelCommandsRouteOnlyThroughTheRequestedWpfElement()
    {
        var row = new RoutedRow();
        var panel = new StackPanel { DataContext = row };
        int selected = 0, other = 0, executed = 0;
        var companion = CreateWindow();
        try
        {
            companion.CommandBindings.Add(new CommandBinding(row.Command, (_, _) => executed++, (_, _) => other++));
            panel.CommandBindings.Add(new CommandBinding(row.Command, (_, _) => executed++, (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, panel) && e.Parameter is 12) selected++;
                e.CanExecute = true;
                e.Handled = true;
            }));
            await WithPropertyTarget(panel, async (client, targetId, elementId) =>
            {
                var page = await client.Tool("get_commands", new { targetId, elementId });
                Assert.Equal(0, selected);
                var result = await client.Tool("evaluate_commands", new
                {
                    targetId, elementId, evaluationId = page.GetProperty("evaluationId").GetString(),
                    commandNames = new[] { "Save" }, parameter = 12
                });
                Assert.Equal("Allowed", result.GetProperty("commands")[0].GetProperty("state").GetString());
                Assert.Equal((1, 0, 0), (selected, other, executed));
                var exact = await client.Tool("get_commands", new { targetId, elementId, commandName = "Save" });
                var run = await client.Tool("execute_command", new
                {
                    targetId, elementId, executionId = exact.GetProperty("executionId").GetString(),
                    commandName = "Save", parameter = 12
                });
                Assert.Equal("Returned", run.GetProperty("status").GetString());
                // The binding itself rechecks CanExecute as it handles the Executed event.
                Assert.Equal((3, 0, 1), (selected, other, executed));
            });
        }
        finally { companion.Close(); }
    }
}
