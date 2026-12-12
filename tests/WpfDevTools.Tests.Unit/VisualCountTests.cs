using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [StaFact]
    public void VisualCountNeverReportsAnIncompleteCustomTreeAsACompleteTotal()
    {
        var window = CreateWindow();
        var custom = new UnavailableChild { Child = new Border() };
        ((Grid)window.Content).Children.Add(custom);
        var scope = new WindowInspection(window);
        try
        {
            custom.Unavailable = true;
            var incomplete = scope.CountVisuals(null, default);
            Assert.Null(incomplete.Total);
            Assert.Equal("TreeUnavailable", incomplete.Error);
            custom.Unavailable = false;
            Assert.True(scope.CountVisuals(null, default).Total > 1);
        }
        finally
        {
            custom.Unavailable = false;
            window.Close();
        }
    }

    private sealed class UnavailableChild : Decorator
    {
        public bool Unavailable { get; set; }
        public bool CancelledByControl { get; set; }
        protected override Visual GetVisualChild(int index)
        {
            if (CancelledByControl) throw new OperationCanceledException("SyntheticSecret");
            if (Unavailable) throw new InvalidOperationException("SyntheticSecret");
            return base.GetVisualChild(index);
        }
    }

    [WpfFact]
    public async Task VisualCountControlCancellationKeepsTheSessionAndItsElement()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var window = CreateWindow();
        var custom = new UnavailableChild { Visibility = Visibility.Collapsed, Child = new Border() };
        ((Grid)window.Content).Children.Add(custom);
        window.UpdateLayout();
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            var summary = await client.Tool("get_ui_summary", new { targetId });
            var elementId = Assert.Single(summary.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            custom.CancelledByControl = true;
            var failure = await client.Tool("get_visual_count", new { targetId }, success: false);
            custom.CancelledByControl = false;
            Assert.Equal("TreeUnavailable", failure.GetProperty("code").GetString());
            Assert.False(failure.TryGetProperty("total", out _));
            Assert.DoesNotContain("SyntheticSecret", failure.GetRawText());
            await client.Tool("ping", new { targetId });
            await client.Tool("get_interaction_readiness", new { targetId, elementId });
            await client.Tool("get_visual_count", new { targetId, elementId });
        }
        finally
        {
            custom.CancelledByControl = false;
            stop.Cancel();
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [StaFact]
    public void VisualCountOverBudgetReturnsNoTotalAndCancellationRetiresOnlyItsOwnId()
    {
        var window = CreateWindow();
        try
        {
            var scope = new WindowInspection(window);
            var button = Assert.Single(scope.Summarize().Elements);
            Assert.Throws<OperationCanceledException>(() =>
                scope.CountVisuals(button.ElementId, new CancellationToken(true)));
            Assert.Null(scope.CountVisuals(button.ElementId, default).Total);
            var panel = new StackPanel { Visibility = Visibility.Collapsed };
            ((Grid)window.Content).Children.Add(panel);
            var original = scope.CountVisuals(null, default).Total!.Value;
            for (int i = original; i < 12000; i++) panel.Children.Add(new Border());
            Assert.Equal(12000, scope.CountVisuals(null, default).Total);
            panel.Children.Add(new Border());
            var capped = scope.CountVisuals(null, default);
            Assert.Equal("TreeLimit", capped.Error);
            Assert.Null(capped.Total);
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task VisualCountMeasuresRealizedNodesAndChecksTheOriginalRow()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var window = CreateWindow();
        var root = (Grid)window.Content;
        var button = (Button)((Grid)root.Children[0]).Children[0];
        button.DataContext = new object();
        var list = new ListBox { Height = 80, ItemsSource = Enumerable.Range(0, 10000) };
        root.Children.Add(list);
        root.Children.Add(new Border { Visibility = Visibility.Collapsed, Child = new Border() });
        window.UpdateLayout();
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var targetId = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            var rows = await client.Tool("get_ui_summary", new { targetId });
            var id = Assert.Single(rows.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            var all = await client.Tool("get_visual_count", new { targetId });
            Assert.True(all.GetProperty("rootIncluded").GetBoolean());
            Assert.False(all.GetProperty("truncated").GetBoolean());
            Assert.Equal("wpf", all.GetProperty("framework").GetString());
            Assert.Equal("wpf-window", all.GetProperty("rootKind").GetString());
            Assert.Equal(Expected(window), all.GetProperty("total").GetInt32());
            Assert.InRange(Expected(window), 10, 9999);
            Assert.DoesNotContain("SyntheticSecret", all.GetRawText());
            var branch = await client.Tool("get_visual_count", new { targetId, elementId = id });
            Assert.Equal("element", branch.GetProperty("rootKind").GetString());
            Assert.Equal(Expected(button), branch.GetProperty("total").GetInt32());
            Assert.True(Expected(button) > 1);
            await client.Tool("get_interaction_readiness", new { targetId, elementId = id });
            await Reject("InvalidElement", targetId, "");
            await Reject("StaleTarget", Guid.NewGuid().ToString("N"), id);
            button.DataContext = new object();
            await Reject("StaleElement", targetId, id);
            await client.Tool("ping", new { targetId });

            async Task Reject(string code, string? targetId, string? elementId)
            {
                var bad = await client.Tool("get_visual_count", new { targetId, elementId }, success: false);
                Assert.Equal(code, bad.GetProperty("code").GetString());
                Assert.False(bad.TryGetProperty("total", out _));
            }
        }
        finally
        {
            stop.Cancel();
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(5));
        }

        static int Expected(DependencyObject node) => 1 + Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(node))
            .Sum(i => Expected(VisualTreeHelper.GetChild(node, i)));
    }
}
