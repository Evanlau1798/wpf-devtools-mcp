using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private const string LeakTool = "find_binding_leaks";

    private sealed class CohortRow
    {
        public int Reads;
        public double Number { get { Reads++; return 120; } }
        public override bool Equals(object? obj) => throw new InvalidOperationException("User equality.");
        public override int GetHashCode() => 1;
        public override string ToString() => throw new InvalidOperationException("User formatting.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Rebind(FrameworkElement panel, List<Binding>? keep, CohortRow? row = null)
    {
        var definition = new Binding("Number") { Mode = BindingMode.OneTime, Source = row ?? new CohortRow() };
        panel.SetBinding(FrameworkElement.WidthProperty, definition);
        keep?.Add(definition);
    }

    private static async Task ReclaimTestObjects()
    {
        for (int i = 0; i < 2; i++)
        {
            await Task.Delay(60);
            await Task.Run(() =>
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
                GC.WaitForPendingFinalizers();
            });
        }
    }

    [WpfFact]
    public async Task RetentionSamplesIntermediateRebindingsDuringRendering()
    {
        var panel = new StackPanel();
        var first = new CohortRow();
        var middle = new CohortRow();
        Rebind(panel, null, first);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            int before = first.Reads;
            var scope = new { targetId, elementId, propertyName = "Width" };
            var start = await client.Tool(LeakTool, scope);
            var observationId = start.GetProperty("observationId").GetString();
            var frames = client.Tool("get_render_stats", new { targetId });
            await Task.Delay(180);
            Rebind(panel, null, middle);
            int reads = middle.Reads;
            await Task.Delay(280);
            Assert.False(frames.IsCompleted);
            Rebind(panel, null);
            Assert.Equal("Rendering", (await frames).GetProperty("eventName").GetString());
            var stopped = await client.Tool(LeakTool, new { targetId, elementId, propertyName = "Width",
                action = "stop", observationId });
            Assert.Equal(3, stopped.GetProperty("evidence").GetProperty("distinct").GetInt32());
            Assert.Equal(before, first.Reads);
            Assert.Equal(reads, middle.Reads);
        });
    }

    [WpfFact]
    public async Task RetentionSeparatesExplicitBindingsFromTheAppsOwnCache()
    {
        var panel = new StackPanel();
        List<Binding> keep = [];
        var first = new CohortRow();
        var cached = new CohortRow();
        Rebind(panel, keep, first);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var scope = new { targetId, elementId, propertyName = "Width", processId = Environment.ProcessId, threshold = 1 };
            int before = first.Reads;
            var start = await client.Tool(LeakTool, scope);
            Assert.Equal(before, first.Reads);
            Assert.Equal("inconclusive", start.GetProperty("evidence").GetProperty("finding").GetString());
            var observationId = start.GetProperty("observationId").GetString();
            var read = new { targetId, elementId, propertyName = "Width", action = "read", observationId, threshold = 1 };
            Rebind(panel, null, cached);
            var firstReport = (await client.Tool(LeakTool, read)).GetProperty("evidence");
            Assert.Equal(2, firstReport.GetProperty("distinct").GetInt32());
            Assert.Equal(1, firstReport.GetProperty("ended").GetInt32());
            Rebind(panel, null);
            await client.Tool(LeakTool, read);
            await ReclaimTestObjects();
            var held = (await client.Tool(LeakTool, read)).GetProperty("evidence");
            Assert.Equal("potential", held.GetProperty("finding").GetString());
            Assert.Equal(2, held.GetProperty("surviving").GetInt32());
            Assert.Equal(1, held.GetProperty("associated").GetInt32());
            Assert.Equal(1, Assert.Single(held.GetProperty("candidates").EnumerateArray()).GetInt32());
            keep.Clear();
            await ReclaimTestObjects();
            var released = (await client.Tool(LeakTool, read with { action = "stop" })).GetProperty("evidence");
            Assert.Equal("belowThreshold", released.GetProperty("finding").GetString());
            Assert.Empty(released.GetProperty("candidates").EnumerateArray());
            Assert.Equal(before, first.Reads);
            GC.KeepAlive(cached);
            await client.Tool(LeakTool, read, false);
        });
    }

    [WpfFact]
    public async Task RetentionRejectsOtherTargetsAndDiscardsTheCohortOnReselection()
    {
        var panel = new StackPanel();
        Rebind(panel, null);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var scope = new { targetId, elementId, propertyName = "Width", processId = Environment.ProcessId };
            var wrong = await client.Tool(LeakTool, scope with { processId = Environment.ProcessId + 1 }, false);
            Assert.Equal("StaleTarget", wrong.GetProperty("code").GetString());
            await client.Tool(LeakTool, scope with { propertyName = "DataContext" }, false);
            await client.Tool(LeakTool, scope with { propertyName = "Opacity" }, false);
            var start = await client.Tool(LeakTool, scope);
            Assert.Equal(100, start.GetProperty("threshold").GetInt32());
            var duplicate = await client.Tool(LeakTool, scope, false);
            Assert.Equal("ObservationActive", duplicate.GetProperty("code").GetString());
            var observationId = start.GetProperty("observationId").GetString();
            var read = new { targetId, elementId, propertyName = "Width", action = "read", observationId, threshold = 100 };
            await client.Tool(LeakTool, read with { threshold = 5 }, false);
            await client.Tool(LeakTool, read with { propertyName = "Height" }, false);
            await client.Tool(LeakTool, read with { observationId = Guid.NewGuid().ToString("N") }, false);
            await client.Tool(LeakTool, read);
            await client.Tool("get_ui_summary", new { targetId });
            var stale = await client.Tool(LeakTool, read, false);
            Assert.Equal("StaleObservation", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("evidence", out _));
        });
    }

    [WpfFact]
    public async Task RetentionTimerSamplesSameValueChangesAndStopsOnDataRecycling()
    {
        var panel = new StackPanel();
        Rebind(panel, null);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var start = await client.Tool(LeakTool, new { targetId, elementId, propertyName = "Width" });
            var observationId = start.GetProperty("observationId").GetString();
            for (int i = 0; i < 3; i++)
            {
                Rebind(panel, null);
                await Task.Delay(225);
            }
            var read = new { targetId, elementId, propertyName = "Width", action = "read", observationId };
            var current = await client.Tool(LeakTool, read);
            Assert.Equal(4, current.GetProperty("evidence").GetProperty("distinct").GetInt32());
            panel.DataContext = new object();
            panel.DataContext = null;
            var stale = await client.Tool(LeakTool, read, false);
            Assert.Equal("StaleObservation", stale.GetProperty("code").GetString());
        });
    }
}
