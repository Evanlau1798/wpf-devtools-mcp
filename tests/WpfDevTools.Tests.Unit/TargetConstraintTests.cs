using System.Windows.Interop;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [WpfFact]
    public async Task UnknownArgumentsCannotSilentlyBroadenSelectionOrReplaceTheCurrentSummary()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var window = CreateWindow("OnlyEnabledWindow");
        await using var client = new Client();
        try
        {
            var listener = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
            await client.Initialize();
            await Reject("connect", new { windowFilter = "SyntheticSecret" });
            await Reject("connect", new { selectionStrategy = "first" });
            await Reject("connect", new { processID = Environment.ProcessId });
            await Reject("connect", new { framework = "winui", windowId = 4 });

            var connection = await client.Tool("connect", new { processId = Environment.ProcessId });
            var targetId = connection.GetProperty("targetId").GetString();
            var scene = await client.Tool("get_ui_summary", new { targetId });
            var elementId = scene.GetProperty("elements")[0].GetProperty("elementId").GetString();
            await Reject("get_ui_summary", new { targetId, depthMode = "semantic" });
            await Reject("get_interaction_readiness", new { targetId, elementId, interactionType = "click" });
            await Reject("disconnect", new { targetId, processId = int.MaxValue });
            var current = await client.Tool("get_interaction_readiness", new { targetId, elementId });
            Assert.Equal("Observed", current.GetProperty("status").GetString());
            await client.Tool("disconnect", new { targetId });
            stop.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { window.Close(); }

        async Task Reject(string name, object args)
        {
            var error = await client.Tool(name, args, success: false);
            Assert.Equal("UnknownArgument", error.GetProperty("code").GetString());
            Assert.DoesNotContain("SyntheticSecret", error.GetRawText());
        }
    }

    [WpfFact]
    public async Task ExplicitTargetCannotFallThroughToTheOnlyEnabledWindow()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ordinary = CreateWindow("OrdinaryWindow");
        var enabled = CreateWindow("EnabledWindow");
        await using var client = new Client();
        try
        {
            long wrong = new WindowInteropHelper(ordinary).Handle.ToInt64();
            long right = new WindowInteropHelper(enabled).Handle.ToInt64();
            var listener = WpfInspectionHost.ListenAsync(enabled, client.Executable, stop.Token);
            await client.Initialize();
            int processId = Environment.ProcessId;
            foreach (object constrain in new object[]
                     {
                         new { processId, windowHandle = wrong },
                         new { processId = int.MaxValue, windowHandle = right },
                         new { processId = int.MaxValue },
                         new { windowHandle = wrong }
                     })
            {
                var result = await client.Tool("connect", constrain, success: false);
                Assert.Equal("TargetNotEnabled", result.GetProperty("code").GetString());
                Assert.False(result.TryGetProperty("choices", out _));
                Assert.False(result.TryGetProperty("targetId", out _));
            }
            var invalid = await client.Tool("connect", new { processId = 0 }, success: false);
            Assert.Equal("InvalidTarget", invalid.GetProperty("code").GetString());
            var match = await client.Tool("connect", new { processId, windowHandle = right });
            var targetId = match.GetProperty("targetId").GetString();
            Assert.Equal("wpf-sdk", match.GetProperty("mode").GetString());
            var scene = await client.Tool("get_ui_summary", new { targetId });
            Assert.Equal("EnabledWindow", scene.GetProperty("elements")[0].GetProperty("name").GetString());
            await client.Tool("disconnect", new { targetId });
            stop.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { ordinary.Close(); enabled.Close(); }
    }
    [WpfFact]
    public async Task ExplicitTargetNarrowsDiscoveryAndChoices()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var first = CreateWindow("A");
        var second = CreateWindow("B");
        await using var client = new Client();
        try
        {
            var one = WpfInspectionHost.ListenAsync(first, client.Executable, stop.Token);
            var two = WpfInspectionHost.ListenAsync(second, client.Executable, stop.Token);
            await client.Initialize();
            int processId = Environment.ProcessId;
            var windowHandle = new WindowInteropHelper(first).Handle.ToInt64();
            var candidates = await client.Tool("connect", new { processId }, success: false);
            var mismatch = candidates.GetProperty("choices").EnumerateArray()
                .Single(x => x.GetProperty("windowHandle").GetInt64() != windowHandle);
            var choiceId = mismatch.GetProperty("choiceId").GetString();
            var rejected = await client.Tool("connect", new { processId, windowHandle, choiceId }, success: false);
            Assert.Equal("TargetNotEnabled", rejected.GetProperty("code").GetString());
            var match = await client.Tool("connect", new { processId, windowHandle });
            var targetId = match.GetProperty("targetId").GetString();
            var scene = await client.Tool("get_ui_summary", new { targetId });
            Assert.Equal("A", scene.GetProperty("elements")[0].GetProperty("name").GetString());
            await client.Tool("disconnect", new { targetId });
            stop.Cancel();
            await Task.WhenAll(one, two).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { first.Close(); second.Close(); }
    }
}
