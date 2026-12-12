using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task EnabledUnnamedCardsReportTheActualCommandBindingWithoutCommandOrParameterEvaluation()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var window = CreateWindow();
        var action = new TrackedCommand();
        var row = new { Open = action };
        var panel = new StackPanel();
        var cards = new List<NavigationCard>();
        for (int i = 0; i < 3; i++)
        {
            var card = new NavigationCard
            {
                DataContext = i == 1 ? row : new { Model = row },
                Height = 30, CommandParameter = "PrivateParameter", Content = "PrivateCaption"
            };
            card.SetBinding(ButtonBase.CommandProperty, new Binding("Model.Open"));
            cards.Add(card);
            panel.Children.Add(card);
        }
        panel.Children.Add(new Button { Name = "Unbound" });
        window.Content = panel;
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await using var client = new Client();
        var listener = WpfDevTools.Inspector.WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            await client.Initialize();
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            int before = action.Queries;
            var summary = await client.Tool("get_ui_summary", new { targetId, kind = "commands" });
            var entries = summary.GetProperty("elements").EnumerateArray().ToArray();
            Assert.Equal(3, entries.Length);
            Assert.DoesNotContain("Private", summary.GetRawText());
            Assert.Equal(3, entries.Select(e => e.GetProperty("location").GetString()).Distinct().Count());
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal("NavigationCard", entries[i].GetProperty("controlType").GetString());
                string? elementId = entries[i].GetProperty("elementId").GetString();
                var result = await client.Tool("get_interaction_readiness", new { targetId, elementId });
                Assert.DoesNotContain("Private", result.GetRawText());
                Assert.True(result.GetProperty("path")[0].GetProperty("effective").GetBoolean());
                Assert.False(result.GetProperty("commandEvaluated").GetBoolean());
                var binding = result.GetProperty("commandBinding");
                Assert.Equal(i == 1 ? "PathError" : "Active", binding.GetProperty("status").GetString());
                Assert.Equal(i != 1, binding.GetProperty("hasCommand").GetBoolean());
                Assert.Equal("Model.Open", binding.GetProperty("path").GetString());
            }
            Assert.Equal(before, action.Queries);
            Assert.Equal(0, action.Executions);
            cards[0].SetBinding(ButtonBase.CommandProperty, new Binding("Model.Open"));
            var stale = await client.Tool("get_interaction_readiness", new
            {
                targetId, elementId = entries[0].GetProperty("elementId").GetString()
            }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            await client.Tool("disconnect", new { targetId });
        }
        finally
        {
            window.Close();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class NavigationCard : ButtonBase;

    private sealed class TrackedCommand : ICommand
    {
        public int Queries { get; private set; }
        public int Executions { get; private set; }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) { Queries++; return true; }
        public void Execute(object? parameter) => Executions++;
    }
}
