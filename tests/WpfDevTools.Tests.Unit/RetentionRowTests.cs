using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class TrackedRow
    {
        public int Reads;
        public double Number { get { Reads++; return 118; } }
        public override string ToString() => throw new InvalidOperationException("Formatter called");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisplayRow(FrameworkElement field, List<Binding>? hold = null,
        TrackedRow? model = null, bool inherited = false)
    {
        var row = model ?? new TrackedRow();
        field.ClearValue(FrameworkElement.WidthProperty);
        field.DataContext = row;
        var binding = new Binding(nameof(TrackedRow.Number)) { Mode = BindingMode.OneWay };
        if (!inherited) binding.Source = row;
        field.SetBinding(FrameworkElement.WidthProperty, binding);
        hold?.Add(binding);
        return new(row);
    }

    [WpfFact]
    public async Task RetentionRowsUseOnlyExplicitSamplesAcrossFreshSelectionsAndNoTimer()
    {
        var field = new Border { Name = "Recycled" };
        var sibling = new Border { Name = "Sibling" };
        var panel = new StackPanel { Children = { field, sibling } };
        List<Binding> held = [];
        var first = DisplayRow(field, held);
        var cached = new TrackedRow();
        DisplayRow(sibling);
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            async Task<string> Select(string name)
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
                return Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                    n => n.GetProperty("name").GetString() == name).GetProperty("elementId").GetString()!;
            }
            var scope = new { targetId, elementId = await Select(field.Name), propertyName = "Width",
                threshold = 1, sampleRows = true };
            var start = await client.Tool(LeakTool, scope);
            Assert.Equal("explicitRows", start.GetProperty("sampling").GetString());
            Assert.False(start.TryGetProperty("samplePeriodMs", out _));
            Assert.False(start.GetProperty("provesLeak").GetBoolean());
            Assert.Equal(1, start.GetProperty("evidence").GetProperty("samples").GetInt32());
            var observationId = start.GetProperty("observationId").GetString();
            var read = new { targetId, scope.elementId, scope.propertyName, scope.threshold,
                scope.sampleRows, action = "read", observationId };
            await Task.Delay(220);
            var skipped = DisplayRow(field);
            await Task.Delay(120);
            var old = await client.Tool(LeakTool, read, false);
            Assert.Equal("StaleElement", old.GetProperty("code").GetString());
            Assert.False(old.TryGetProperty("evidence", out _));
            DisplayRow(field, model: cached, inherited: true);
            var wrongField = await client.Tool(LeakTool, read with { elementId = await Select(sibling.Name) }, false);
            Assert.Equal("StaleObservation", wrongField.GetProperty("code").GetString());
            var fresh = read with { elementId = await Select(field.Name) };
            int before = cached.Reads;
            Assert.True(before > 0);
            var incorrect = await client.Tool(LeakTool, fresh with { threshold = 2 }, false);
            Assert.Equal("StaleObservation", incorrect.GetProperty("code").GetString());
            var wrongMode = await client.Tool(LeakTool, fresh with { sampleRows = false }, false);
            Assert.Equal("StaleObservation", wrongMode.GetProperty("code").GetString());
            var second = (await client.Tool(LeakTool, fresh)).GetProperty("evidence");
            Assert.Equal(2, second.GetProperty("samples").GetInt32());
            Assert.Equal(2, second.GetProperty("distinct").GetInt32());
            Assert.Equal(1, second.GetProperty("ended").GetInt32());
            Assert.Equal(before, cached.Reads);
            var temporary = DisplayRow(field, inherited: true);
            await client.Tool(LeakTool, read with { elementId = await Select(field.Name) });
            DisplayRow(field);
            var last = read with { elementId = await Select(field.Name) };
            await client.Tool(LeakTool, last);
            await ReclaimTestObjects();
            Assert.False(skipped.IsAlive);
            Assert.False(temporary.IsAlive);
            Assert.True(first.IsAlive);
            var report = (await client.Tool(LeakTool, last)).GetProperty("evidence");
            Assert.Equal(5, report.GetProperty("samples").GetInt32());
            Assert.Equal(4, report.GetProperty("distinct").GetInt32());
            Assert.Equal(3, report.GetProperty("ended").GetInt32());
            Assert.Equal(1, report.GetProperty("collected").GetInt32());
            Assert.Equal(2, report.GetProperty("surviving").GetInt32());
            Assert.Equal(1, report.GetProperty("associated").GetInt32());
            Assert.Equal("potential", report.GetProperty("finding").GetString());
            Assert.Equal(1, Assert.Single(report.GetProperty("candidates").EnumerateArray()).GetInt32());
            held.Clear();
            await ReclaimTestObjects();
            Assert.False(first.IsAlive);
            var stopped = await client.Tool(LeakTool, last with { action = "stop" });
            var released = stopped.GetProperty("evidence");
            Assert.Equal("belowThreshold", released.GetProperty("finding").GetString());
            Assert.Equal(2, released.GetProperty("collected").GetInt32());
            Assert.Equal(0, released.GetProperty("associated").GetInt32());
            Assert.Equal(1, released.GetProperty("surviving").GetInt32());
            Assert.Empty(released.GetProperty("candidates").EnumerateArray());
            var closed = await client.Tool(LeakTool, last, false);
            Assert.Equal("StaleObservation", closed.GetProperty("code").GetString());
            GC.KeepAlive(cached);
        });
    }

    [WpfFact]
    public async Task RetentionRowsRejectAReplacementAndNeverResurrectTheOldSelection()
    {
        var field = new Border { Name = "Field" };
        DisplayRow(field);
        var panel = new StackPanel { Children = { field } };
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            async Task<string> Select()
            {
                var tree = await client.Tool("get_visual_tree", new { targetId, filter = "Border" });
                return Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                    n => n.GetProperty("name").GetString() == "Field").GetProperty("elementId").GetString()!;
            }
            var scope = new { targetId, elementId = await Select(), propertyName = "Width", sampleRows = true };
            var start = await client.Tool(LeakTool, scope);
            var duplicate = await client.Tool(LeakTool, scope, false);
            Assert.Equal("ObservationActive", duplicate.GetProperty("code").GetString());
            var replacement = new Border { Name = field.Name };
            DisplayRow(replacement);
            panel.Children.Remove(field);
            panel.Children.Add(replacement);
            await Task.Delay(90);
            var stop = new { targetId, elementId = await Select(), scope.propertyName, sampleRows = true,
                action = "stop", observationId = start.GetProperty("observationId").GetString() };
            var failure = await client.Tool(LeakTool, stop, false);
            Assert.Equal("StaleObservation", failure.GetProperty("code").GetString());
            Assert.False(failure.TryGetProperty("evidence", out _));
            await client.Tool("ping", new { targetId });
        });
    }
}
