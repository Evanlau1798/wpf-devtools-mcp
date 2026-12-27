using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using WpfDevTools.Inspector;
using WpfDevTools.Mcp.Server;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public void ProcessListingNeverReusesFactsForAnotherGenerationOfTheSamePid()
    {
        var self = PeerProcess.FromId(Environment.ProcessId)!;
        var listing = new ProcessListing(CancellationToken.None);
        var actual = listing.Describe(new WindowEndpoint(self, 1));
        Assert.Equal("coreclr.dll", actual.RuntimeModule);
        var stale = listing.Describe(new WindowEndpoint(self with { Started = self.Started - 1 }, 1));
        Assert.Null(stale.Architecture);
        Assert.Null(stale.RuntimeModule);
        Assert.Null(stale.HasPackageIdentity);
        Assert.Null(stale.Sources);
    }

    [Fact]
    public async Task DiscoveryNeverWidensAnInvalidScopeOrEnablesAnUnselectedProcess()
    {
        await using var client = new Client();
        await client.Initialize();
        foreach (var framework in new[] { "wpf", "winui" })
        {
            var empty = await client.Tool("get_processes", new { framework, processId = client.HostId });
            Assert.Empty(empty.GetProperty("windows").EnumerateArray());
            var bad = await client.Tool("get_processes", new { framework, processId = 0 }, success: false);
            Assert.Equal("InvalidTarget", bad.GetProperty("code").GetString());
            Assert.False(bad.TryGetProperty("windows", out _));
        }
        Assert.Equal("InvalidFramework", (await client.Tool("get_processes",
            new { framework = "other" }, success: false)).GetProperty("code").GetString());
        Assert.Equal("UnknownArgument", (await client.Tool("get_processes",
            new { windowFilter = "title" }, success: false)).GetProperty("code").GetString());
    }

    [WpfFact]
    public async Task DiscoveryListsOnlyEnabledWindowsAndPingKeepsTheSelectedElement()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        int processId = Environment.ProcessId;
        var first = CreateWindow("First");
        var second = CreateWindow("Second");
        var unrelated = CreateWindow("NotEnabled");
        var tasks = new[] { first, second }.Select(w =>
            WpfInspectionHost.ListenAsync(w, client.Executable, stop.Token)).ToArray();
        try
        {
            var firstId = new WindowInteropHelper(first).Handle.ToInt64();
            var secondId = new WindowInteropHelper(second).Handle.ToInt64();
            var all = await client.Tool("get_processes", new { processId });
            Assert.Equal("wpf", all.GetProperty("framework").GetString());
            Assert.False(all.GetProperty("truncated").GetBoolean());
            Assert.DoesNotContain("DoNotReturnCandidateTitle", all.GetRawText());
            Assert.DoesNotContain(Environment.ProcessPath!, all.GetRawText(), StringComparison.OrdinalIgnoreCase);
            var listed = all.GetProperty("windows").EnumerateArray().ToArray();
            Assert.Equal(2, listed.Length);
            Assert.Equal(new[] { firstId, secondId }.Order(),
                listed.Select(w => w.GetProperty("windowHandle").GetInt64()).Order());
            Assert.All(listed, w =>
            {
                Assert.Equal(processId, w.GetProperty("processId").GetInt32());
                Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                    w.GetProperty("architecture").GetString());
                Assert.Equal("coreclr.dll", w.GetProperty("runtimeModule").GetString());
                Assert.False(w.GetProperty("hasPackageIdentity").GetBoolean());
                Assert.Equal(System.IO.Path.GetFileName(Environment.ProcessPath), w.GetProperty("executableName").GetString());
            });
            var missing = await client.Tool("get_processes", new { processId,
                windowHandle = new WindowInteropHelper(unrelated).Handle.ToInt64() });
            Assert.Empty(missing.GetProperty("windows").EnumerateArray());
            var opened = await client.Tool("connect", new { processId, windowHandle = secondId });
            string targetId = opened.GetProperty("targetId").GetString()!;
            var summary = await client.Tool("get_ui_summary", new { targetId });
            string? elementId = Assert.Single(summary.GetProperty("elements").EnumerateArray()).GetProperty("elementId").GetString();
            var wrong = await client.Tool("ping", new { targetId = "wrong" }, success: false);
            Assert.Equal("StaleTarget", wrong.GetProperty("code").GetString());
            var ping = await client.Tool("ping", new { targetId });
            Assert.Equal("wpf-dispatcher", ping.GetProperty("probe").GetString());
            Assert.Equal(targetId, ping.GetProperty("targetId").GetString());
            Assert.Equal(secondId, ping.GetProperty("windowHandle").GetInt64());
            Assert.Equal(processId, ping.GetProperty("processId").GetInt32());
            Assert.True(ping.GetProperty("elapsedMs").GetDouble() >= 0);
            Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                ping.GetProperty("runtime").GetString());
            Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                ping.GetProperty("architecture").GetString());
            Assert.DoesNotContain("DoNotReturnCandidateTitle", ping.GetRawText());
            await client.Tool("get_interaction_readiness", new { targetId, elementId });
            second.Close();
            await tasks[1].WaitAsync(TimeSpan.FromSeconds(3));
            var closed = await client.Tool("ping", new { targetId }, success: false);
            Assert.Equal("StaleTarget", closed.GetProperty("code").GetString());
            Assert.False(closed.TryGetProperty("elapsedMs", out _));
        }
        finally
        {
            stop.Cancel();
            first.Close();
            if (second.IsLoaded) second.Close();
            unrelated.Close();
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    [WpfTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoveryInterruptedAfterStartingKeepsTheTargetAndElement(bool cancel)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var listing = new CancellationTokenSource();
        var window = CreateWindow();
        var listener = WindowEndpoint.ListenAsync(window, Environment.ProcessPath!, stop.Token);
        using var session = new PreviewSession(() =>
        {
            if (!cancel) throw new System.IO.IOException("SyntheticSecret");
            listing.Cancel();
            return [];
        });
        try
        {
            var connected = await session.Connect(stop.Token, processId: Environment.ProcessId);
            var target = connected.StructuredContent!.Value.GetProperty("targetId").GetString()!;
            var scene = await session.Summary(target, stop.Token);
            var element = scene.StructuredContent!.Value.GetProperty("elements")[0].GetProperty("elementId").GetString()!;
            if (cancel)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Processes(listing.Token));
            else
            {
                var failed = await session.Processes(listing.Token);
                Assert.True(failed.IsError);
                Assert.DoesNotContain("SyntheticSecret", failed.StructuredContent!.Value.GetRawText());
            }
            var ping = await session.Ping(target, stop.Token);
            Assert.False(ping.IsError, "Interrupted discovery invalidated the connected window.");
            var result = await session.Inspect(target, element, stop.Token);
            Assert.False(result.IsError, "Interrupted discovery invalidated the original element.");
        }
        finally
        {
            window.Close();
            await listener.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    [WpfFact]
    public async Task PingTimesOutWithoutReportingAHealthyBlockedDispatcher()
    {
        await using var client = new Client();
        await client.Initialize();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var window = CreateWindow();
        var listening = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            var opened = await client.Tool("connect", new { processId = Environment.ProcessId });
            var targetId = opened.GetProperty("targetId").GetString();
            var button = await client.Tool("get_ui_summary", new { targetId });
            Assert.Single(button.GetProperty("elements").EnumerateArray());
            var watch = Stopwatch.StartNew();
            var task = client.Tool("ping", new { targetId }, success: false);
            // Deliberately stall this real window. The client and server communicate over stdio.
            Thread.Sleep(TimeSpan.FromSeconds(4));
            var reply = await task;
            Assert.InRange(watch.Elapsed.TotalSeconds, 4, 10);
            Assert.Equal("Timeout", reply.GetProperty("code").GetString());
            Assert.False(reply.TryGetProperty("elapsedMs", out _));
            var expired = await client.Tool("ping", new { targetId }, success: false);
            Assert.Equal("StaleTarget", expired.GetProperty("code").GetString());
        }
        finally
        {
            window.Close();
            await listening.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }
}
