using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

// Shares the WPF registration table with the MCP process tests.
[Collection("MCP process")]
public sealed class SynchronousBindingStatusTests
{
    [Fact]
    public void SynchronousCapabilityIsAnExplicitWpf8HelloOfferForEveryMode()
    {
        var target = Guid.NewGuid();
        foreach (var old in new[] { InspectionProtocol.Wpf8Hello(target),
            InspectionProtocol.Wpf8Hello(target, launch: true), InspectionProtocol.Wpf8Hello(target, reuse: false),
            InspectionProtocol.Wpf8Hello(target, reuse: true) })
        {
            var json = System.Text.Json.JsonSerializer.SerializeToNode(old, PipeFrame.Options)!.AsObject();
            Assert.False(json.ContainsKey("synchronousBindingStatusWatches"));
            json.Add("synchronousBindingStatusWatches", true);
            var offered = System.Text.Json.JsonSerializer.Deserialize<InspectionResponse>(json.ToJsonString(), PipeFrame.Options)!;
            Assert.Equal(old.Mode, offered.Mode);
            Assert.Equal(old.ReusedExistingHost, offered.ReusedExistingHost);
            Assert.Null(offered.BindingStatusWatches);
            Assert.Null(offered.BindingPartWatches);
            Assert.True(offered.SynchronousBindingStatusWatches);
            Assert.Equal(InspectionProtocol.Wpf8Hello(target, old.Mode == InspectionProtocol.Wpf8LaunchMode,
                old.ReusedExistingHost, synchronousBindingStatusWatches: true), offered);
            Assert.True(Mcp.Server.PreviewSession.ValidWpf8Hello(old));
            Assert.True(Mcp.Server.PreviewSession.ValidWpf8Hello(offered));
            Assert.True(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(offered, limited: true));
            Assert.Null(Mcp.Server.PreviewSession.BindingStatusCapability(old, limited: true, localHttp: false));
            Assert.Equal("watchSynchronousBindingStatus",
                Mcp.Server.PreviewSession.BindingStatusCapability(offered, limited: true, localHttp: false));
            Assert.Null(Mcp.Server.PreviewSession.BindingStatusCapability(offered, limited: true, localHttp: true));
            foreach (var invalid in new[] { offered with { SynchronousBindingStatusWatches = false },
                offered with { BindingStatusWatches = true }, offered with { BindingPartWatches = true },
                offered with { BindingStatuses = new BindingHistory("WatchUnavailable") } })
            {
                Assert.False(Mcp.Server.PreviewSession.ValidWpf8Hello(invalid));
                Assert.False(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(invalid, limited: true));
            }
        }
    }

    [Fact]
    public void BindingCapabilitiesRemainRestrictedToTheNegotiatedProfile()
    {
        var full = new InspectionResponse(1, Guid.NewGuid(), Mode: "wpf-sdk",
            BindingStatusWatches: true, BindingPartWatches: true);
        Assert.True(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(full, limited: false));
        Assert.False(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(full with
            { SynchronousBindingStatusWatches = true }, limited: false));
        Assert.False(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(full with
            { SynchronousBindingStatusWatches = false }, limited: false));
        Assert.False(Mcp.Server.PreviewSession.ValidBindingWatchCapabilities(full with
            { BindingStatusWatches = null }, limited: false));
        Assert.Equal("watchBindingStatus", Mcp.Server.PreviewSession.BindingStatusCapability(full, limited: false, localHttp: false));
        Assert.False(InspectionProtocol.SupportsWpf8("watchBinding"));
        Assert.True(InspectionProtocol.SupportsWpf8("watchBinding", synchronousBindingStatusWatches: true));
        Assert.True(InspectionProtocol.SupportsWpf8("bindings"));
        Assert.True(InspectionProtocol.SupportsWpf8("summary"));
        Assert.False(InspectionProtocol.SupportsWpf8("updateBinding", synchronousBindingStatusWatches: true));
    }

    [Fact]
    public void ServerRejectsCrossedRepliesAndOutOfProfileBindingHistory()
    {
        var key = Guid.NewGuid().ToString("N");
        var request = new WatchRequest("Width", "read", key, 0);
        var history = new BindingHistory("active", key, "Width", "Active", false, "Active", false,
            20, 1, 0, [new(1, 10, "PathError", true)]);
        var reply = new InspectionResponse(2, Guid.NewGuid(), BindingStatuses: history);
        bool Valid(InspectionResponse response) => Mcp.Server.PreviewSession.ValidBindingStatusReply(response, request, synchronousOnly: true);
        Assert.True(Valid(reply));
        Assert.False(Valid(reply with { Error = "Unsupported" }));
        Assert.False(Valid(reply with { SynchronousBindingStatusWatches = true }));
        Assert.False(Valid(reply with { BindingStatusWatches = true }));
        Assert.False(Valid(reply with { BindingPartWatches = true }));
        Assert.False(Valid(reply with { BindingStatuses = null }));
        Assert.False(Valid(reply with { BindingStatuses = history with { Current = "AsyncRequestPending" } }));
        Assert.False(Valid(reply with { BindingStatuses = history with { PropertyName = "Height" } }));
        Assert.False(Valid(reply with { BindingStatuses = history with { SubscriptionId = Guid.NewGuid().ToString("N") } }));
        Assert.False(Valid(reply with { BindingStatuses = history with { CurrentUsingFallback = null } }));
        var part = Guid.NewGuid().ToString("N");
        var partReply = reply with { BindingStatuses = history with { BindingPartId = part, PartIndex = 1 } };
        var partRequest = request with { BindingPartId = part };
        Assert.True(Mcp.Server.PreviewSession.ValidBindingStatusReply(partReply, partRequest, synchronousOnly: false));
        Assert.False(Mcp.Server.PreviewSession.ValidBindingStatusReply(partReply, partRequest, synchronousOnly: true));
        var stale = reply with { BindingStatuses = new BindingHistory("StaleSubscription") };
        Assert.True(Valid(stale));
        Assert.False(Valid(stale with { BindingStatuses = new BindingHistory("WatchUnavailable") }));
    }

    [Fact]
    public void SynchronousProfileRejectsAsyncAndPartRepliesButPreservesExistingProfile()
    {
        var key = Guid.NewGuid().ToString("N");
        var request = new WatchRequest("Width", "read", key, 0);
        var page = new BindingHistory("active", key, "Width", "Active", false, "Active", false,
            20, 1, 0, [new(1, 10, "PathError", true)]);
        Assert.True(page.Valid(request, synchronousOnly: true));
        foreach (var incompatible in new[]
        {
            page with { Initial = "AsyncRequestPending" },
            page with { Current = "AsyncRequestPending" },
            page with { Changes = [new(1, 10, "AsyncRequestPending", false)] }
        })
        {
            Assert.True(incompatible.Valid(request));
            Assert.False(incompatible.Valid(request, synchronousOnly: true));
        }
        var part = Guid.NewGuid().ToString("N");
        var partRequest = request with { BindingPartId = part };
        var partReply = page with { BindingPartId = part, PartIndex = 1 };
        Assert.True(partReply.Valid(partRequest));
        Assert.False(partReply.Valid(partRequest, synchronousOnly: true));
        var start = new WatchRequest("Width", "start", null, 0, part);
        Assert.True(new BindingHistory("WatchUnavailable").Valid(start, synchronousOnly: true));
        Assert.False(BindingHistory.Available(start with { SubscriptionId = key }));
        Assert.False(BindingHistory.Available(start with { AfterSequence = 1 }));
        Assert.False(BindingHistory.Available(request with { AfterSequence = -1 }));
        Assert.False(BindingHistory.Available(request with { Action = "follow" }));
        Assert.False(BindingHistory.Available(request with { PropertyName = " " }));
        Assert.False(BindingHistory.Available(request with { BindingPartId = "invalid" }));
        Assert.False(page.Valid(request with { SubscriptionId = part }, synchronousOnly: true));
        Assert.False(page.Valid(request with { PropertyName = "Height" }, synchronousOnly: true));
        Assert.False((page with { Changes = [null!] }).Valid(request, synchronousOnly: true));
    }

    [WpfFact]
    public async Task ExistingNet10MonitorStillObservesUnchangedEffectiveValue()
    {
        var root = new Source();
        var button = new Button { Name = "WatchSample" };
        var expression = button.SetBinding(FrameworkElement.WidthProperty,
            new Binding("Branch.Amount") { Source = root, FallbackValue = 100d });
        var window = new Window
        {
            Content = button, ShowActivated = false, ShowInTaskbar = false,
            Left = -10000, Top = -10000, Height = 90, Width = 180
        };
        var scope = new WindowInspection(window);
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var key = Assert.Single(scope.Summarize().Elements).ElementId;
            var start = new WatchRequest("Width", "start", null, 0);
            var page = scope.WatchBinding(key, start, default);
            Assert.True(page.Valid(start));
            Assert.Equal("started", page.Status);
            Assert.Equal("Active", page.Initial);
            root.Set(new object());
            Assert.Equal(BindingStatus.PathError, expression.Status);
            Assert.Equal(100d, button.Width);
            root.Set(new Leaf(100));
            Assert.Equal(BindingStatus.Active, expression.Status);
            Assert.Equal(100d, button.Width);
            var read = start with { Action = "read", SubscriptionId = page.SubscriptionId };
            page = scope.WatchBinding(key, read, default);
            Assert.True(page.Valid(read));
            Assert.Equal(new[] { "PathError", "Active" }, page.Changes!.Select(c => c.BindingStatus));
            Assert.Equal(new[] { true, false }, page.Changes!.Select(c => c.UsingFallback));
            var stop = read with { Action = "stop", AfterSequence = page.LastSequence };
            Assert.True(scope.WatchBinding(key, stop, default).Valid(stop));
            Assert.Equal("StaleSubscription", scope.WatchBinding(key, read, default).Status);
        }
        finally { scope.EndWatch(); window.Close(); }
    }

    [WpfFact]
    public async Task ExistingNet10MonitorStillAcceptsAsyncPendingAndRecovery()
    {
        var source = new AsyncSource();
        var button = new Button { Name = "AsyncWatchSample" };
        var window = new Window
        {
            Content = button, ShowActivated = false, ShowInTaskbar = false,
            Left = -10000, Top = -10000, Height = 90, Width = 180
        };
        var scope = new WindowInspection(window);
        window.Show();
        try
        {
            var expression = button.SetBinding(FrameworkElement.WidthProperty,
                new Binding(nameof(AsyncSource.Amount)) { Source = source, IsAsync = true, FallbackValue = 100d });
            await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(BindingStatus.AsyncRequestPending, expression.Status);
            var key = Assert.Single(scope.Summarize().Elements).ElementId;
            var start = new WatchRequest("Width", "start", null, 0);
            var page = scope.WatchBinding(key, start, default);
            Assert.True(page.Valid(start));
            Assert.True(page.Status == "started", page.Status);
            Assert.Equal("AsyncRequestPending", page.Initial);
            Assert.True(page.InitialUsingFallback);
            Assert.False(page.Valid(start, synchronousOnly: true));
            source.Finish.TrySetResult(100d);
            for (int i = 0; i < 250 && expression.Status != BindingStatus.Active; i++) await Task.Delay(15);
            Assert.Equal(BindingStatus.Active, expression.Status);
            var stop = start with { Action = "stop", SubscriptionId = page.SubscriptionId };
            var ended = scope.WatchBinding(key, stop, default);
            Assert.True(ended.Valid(stop));
            Assert.Equal("Active", Assert.Single(ended.Changes!).BindingStatus);
            Assert.False(ended.CurrentUsingFallback);
            Assert.Equal(1, Volatile.Read(ref source.Reads));
        }
        finally { source.Finish.TrySetResult(100d); scope.EndWatch(); window.Close(); }
    }

    private sealed class AsyncSource
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<double> Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Reads;
        public double Amount
        {
            get
            {
                Interlocked.Increment(ref Reads);
                Entered.TrySetResult();
                return Finish.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            }
        }
    }
    private sealed record Leaf(double Amount);
    private sealed class Source : INotifyPropertyChanged
    {
        private object branch = new Leaf(100);
        public object Branch => branch;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Set(object value) { branch = value; PropertyChanged?.Invoke(this, new(nameof(Branch))); }
    }
}
