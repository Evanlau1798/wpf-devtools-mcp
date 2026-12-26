using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private const string StatusTool = "watch_binding_status";

    private sealed class StatusRoot : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private object? item = new StatusItem(100);
        public int Reads;
        public object? Branch { get { Reads++; return item; } }
        public void Set(object? next)
        {
            item = next;
            PropertyChanged?.Invoke(this, new(nameof(Branch)));
        }
    }

    private sealed class BrokenLeaf
    {
        public int Reads;
        public double Amount { get { Reads++; throw new InvalidOperationException("not disclosed"); } }
    }
    private sealed record StatusItem(double Amount);
    private sealed class StatusConverter : IValueConverter
    {
        internal int Calls;
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Calls++;
            return value switch { 222d => DependencyProperty.UnsetValue, 333d => Binding.DoNothing, _ => value };
        }
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    [WpfFact]
    public async Task BindingStatusSeparatesActualNotificationsFromTheCurrentSnapshot()
    {
        var panel = new StackPanel();
        var source = new StatusRoot();
        var converter = new StatusConverter();
        var binding = new Binding("Branch.Amount")
            { Source = source, Converter = converter, FallbackValue = 100d, Mode = BindingMode.OneWay };
        panel.SetBinding(FrameworkElement.WidthProperty, binding);

        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var propertyName = "Width";
            int reads = source.Reads, calls = converter.Calls;
            var started = await client.Tool(StatusTool, new { targetId, elementId, propertyName });
            var subscriptionId = started.GetProperty("subscriptionId").GetString();
            Assert.Equal("Active", started.GetProperty("initial").GetString());
            Assert.Equal(reads, source.Reads);
            Assert.Equal(calls, converter.Calls);
            source.Set(new object());
            source.Set(null);
            source.Set(new StatusItem(100));
            source.Set(new StatusItem(222));
            source.Set(new StatusItem(333));
            Assert.Equal(100, panel.Width);
            var read = new { targetId, elementId, propertyName, action = "read", subscriptionId };
            var result = await client.Tool(StatusTool, read);
            Assert.Equal(new[] { "PathError", "PathError", "Active", "UpdateTargetError" },
                result.GetProperty("changes").EnumerateArray().Select(item => item.GetProperty("bindingStatus").GetString()));
            Assert.Equal("Active", result.GetProperty("current").GetString());
            Assert.Equal(new[] { true, true, false, true },
                result.GetProperty("changes").EnumerateArray().Select(item => item.GetProperty("usingFallback").GetBoolean()));
            Assert.Equal(reads + 5, source.Reads);
            Assert.Equal(calls + 3, converter.Calls);
            var broken = new BrokenLeaf();
            source.Set(broken);
            var failed = await client.Tool(StatusTool, read);
            Assert.Equal("Active", failed.GetProperty("current").GetString());
            Assert.True(failed.GetProperty("currentUsingFallback").GetBoolean());
            Assert.Equal(1, broken.Reads);
            Assert.DoesNotContain("not disclosed", failed.GetRawText());
            for (int i = 0; i < 69; i++) source.Set(new StatusItem(100));
            var stopped = await client.Tool(StatusTool, new
                { targetId, elementId, propertyName, subscriptionId, action = "stop", afterSequence = 4 });
            Assert.Equal(74, stopped.GetProperty("lastSequence").GetInt64());
            Assert.Equal(6, stopped.GetProperty("missed").GetInt64());
            Assert.Equal(64, stopped.GetProperty("changes").GetArrayLength());
            Assert.Equal("StaleSubscription", (await client.Tool(StatusTool, read, false)).GetProperty("code").GetString());
        });
    }
    [WpfFact]
    public async Task BindingStatusRejectsAnOldSubscriptionAfterRebindingEvenThroughTheSameDeclaration()
    {
        var panel = new StackPanel();
        var original = new Binding("Branch.Amount") { Source = new StatusRoot() };
        panel.SetBinding(FrameworkElement.WidthProperty, original);
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var propertyName = "Width";
            var start = new { targetId, elementId, propertyName };
            var started = await client.Tool(StatusTool, start);
            var subscriptionId = started.GetProperty("subscriptionId").GetString();
            var read = new { targetId, elementId, propertyName, subscriptionId, action = "read" };
            Assert.Equal("WatchActive", (await client.Tool(StatusTool, start, false)).GetProperty("code").GetString());
            BindingOperations.ClearBinding(panel, FrameworkElement.WidthProperty);
            panel.SetBinding(FrameworkElement.WidthProperty, original);
            var stale = await client.Tool(StatusTool, read, false);
            Assert.Equal("StaleSubscription", stale.GetProperty("code").GetString());
            Assert.False(stale.TryGetProperty("changes", out _));
            var next = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            await client.Tool("get_visual_tree", new { targetId });
            var previous = await client.Tool(StatusTool, read with { subscriptionId = next }, false);
            Assert.Equal("StaleSubscription", previous.GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public async Task BindingStatusAndEffectiveValueHaveIndependentSubscriptions()
    {
        var panel = new StackPanel();
        var source = new StatusRoot();
        panel.SetBinding(FrameworkElement.HeightProperty,
            new Binding("Branch.Amount") { Source = source, FallbackValue = 100d });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var start = new { targetId, elementId, propertyName = "Height" };
            var id = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            var valueId = (await client.Tool("watch_dp_changes", start)).GetProperty("subscriptionId").GetString();
            var read = new { targetId, elementId, start.propertyName, subscriptionId = id, action = "read" };
            async Task<string?> Error(object args) =>
                (await client.Tool(StatusTool, args, false)).GetProperty("code").GetString();
            Assert.Equal("InvalidWatch", await Error(start with { propertyName = " " }));
            Assert.Equal("InvalidWatch", await Error(read with { subscriptionId = null }));
            Assert.Equal("StaleSubscription", await Error(read with { subscriptionId = valueId }));
            Assert.Equal("StaleSubscription", await Error(read with { propertyName = "Width" }));
            Assert.Equal("StaleSubscription", await Error(read with { elementId = Guid.NewGuid().ToString("N") }));
            Assert.Equal("InvalidSequence", await Error(new { targetId, elementId, start.propertyName,
                subscriptionId = id, action = "stop", afterSequence = 1 }));
            source.Set(new object());
            var dp = await client.Tool("watch_dp_changes", read with { subscriptionId = valueId, action = "stop" });
            Assert.Equal(0, dp.GetProperty("lastSequence").GetInt64());
            source.Set(new StatusItem(100));
            int batches = 0;
            client.Notification = (method, data) =>
            {
                if (method != "notifications/wpf-devtools/bindingStatus") return;
                Assert.Equal(id, data.GetProperty("subscriptionId").GetString());
                Assert.Equal(2, data.GetProperty("changes").GetArrayLength());
                batches++;
            };
            var follow = await client.Tool(StatusTool, read with { action = "follow" });
            Assert.Equal(1, batches);
            Assert.Equal(batches, follow.GetProperty("notificationCount").GetInt32());
            panel.DataContext = new object();
            panel.DataContext = null;
            Assert.Equal("StaleSubscription", await Error(read));
            await client.Tool(StatusTool, start);
            await client.Tool("get_ui_summary", new { targetId });
            Assert.Equal("StaleElement", await Error(start));
        });
    }

    [WpfFact]
    public async Task BindingStatusRejectsForeignDataDuringATemporaryAncestorChange()
    {
        var source = new StatusRoot();
        var panel = new StackPanel { DataContext = source };
        panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Branch.Amount") { FallbackValue = 100d });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var propertyName = "Width";
            var start = new { targetId, elementId, propertyName };
            var id = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            var parent = Window.GetWindow(panel);
            parent.DataContext = new object();
            source.Set(null);
            parent.DataContext = null;
            var read = new { targetId, elementId, propertyName, subscriptionId = id, action = "read" };
            Assert.Equal("StaleSubscription", (await client.Tool(StatusTool, read, false)).GetProperty("code").GetString());
        });
    }

    [WpfFact]
    public async Task BindingStatusUsesOnlyLocalSynchronousPlainExpressions()
    {
        var panel = new StackPanel { Width = 100 };
        var source = new StatusRoot();
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var start = new { targetId, elementId, propertyName = "Width" };
            async Task Reject() => Assert.Equal("WatchUnavailable",
                (await client.Tool(StatusTool, start, false)).GetProperty("code").GetString());
            await Reject();
            panel.SetBinding(FrameworkElement.WidthProperty,
                new MultiBinding { StringFormat = "{0}", Bindings = { new Binding("Branch.Amount") { Source = source } } });
            await Reject();
            panel.SetBinding(FrameworkElement.WidthProperty,
                new Binding("Branch.Amount") { Source = source, IsAsync = true });
            await Reject();
            panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Branch.Amount") { Source = source });
            var id = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            panel.Visibility = Visibility.Collapsed;
            panel.Visibility = Visibility.Visible;
            var read = new { targetId, elementId, start.propertyName, subscriptionId = id, action = "read" };
            Assert.Equal("StaleSubscription", (await client.Tool(StatusTool, read, false)).GetProperty("code").GetString());
        });
    }

    [Fact]
    public void BindingStatusWireRejectsInventedSequencesMissingFlagsAndCrossedReplies()
    {
        var key = Guid.NewGuid().ToString("N");
        var request = new WpfDevTools.Inspector.WatchRequest("Width", "read", key, 1);
        var history = new WpfDevTools.Inspector.BindingHistory("active", key, "Width",
            "Active", false, "Active", true, 90, 2, 0, [new(2, 40, "UpdateTargetError", true)]);
        Assert.True(history.Valid(request));
        Assert.False((history with { CurrentUsingFallback = null }).Valid(request));
        Assert.False((history with { LastSequence = 4 }).Valid(request));
        Assert.False((history with { Changes = [new(2, 91, "Active", false)] }).Valid(request));
        Assert.False((history with { Changes = [new(1, 40, "Active", false)] }).Valid(request));
        Assert.False((history with { Changes = [new(2, 40, "other", false)] }).Valid(request));
        Assert.False(history.Valid(request with { Action = "stop" }));
        Assert.False(history.Valid(request with { SubscriptionId = Guid.NewGuid().ToString("N") }));
        Assert.False(history.Valid(request with { PropertyName = "Height" }));
    }

    [WpfFact]
    public async Task BindingStatusReleasesItsListenerOnStopRebindUnloadAndDisconnect()
    {
        var panel = new StackPanel();
        var source = new StatusRoot();
        var dp = FrameworkElement.WidthProperty;
        var binding = new Binding("Branch.Amount") { Source = source };
        var expression = panel.SetBinding(dp, binding);
        var field = typeof(BindingExpressionBase).GetField("ValueChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        int Count() => (field.GetValue(expression) as Delegate)?.GetInvocationList().Length ?? 0;
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            int prior = Count();
            var start = new { targetId, elementId, propertyName = "Width" };
            async Task<string> Start()
            {
                var result = await client.Tool(StatusTool, start);
                Assert.Equal(prior + 1, Count());
                return result.GetProperty("subscriptionId").GetString()!;
            }
            var stop = new { targetId, elementId, start.propertyName, subscriptionId = await Start(), action = "stop" };
            await client.Tool(StatusTool, stop);
            Assert.Equal(prior, Count());
            var second = await Start();
            var replacement = panel.SetBinding(dp, new Binding("Branch.Amount") { Source = source });
            await client.Tool(StatusTool, stop with { subscriptionId = second }, false);
            Assert.Equal(prior, Count());
            expression = replacement;
            await Start();
            var window = Window.GetWindow(panel);
            window.Content = null;
            await panel.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Assert.Equal(prior, Count());
            window.Content = panel;
            window.UpdateLayout();
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "StackPanel" });
            elementId = tree.GetProperty("nodes")[0].GetProperty("elementId").GetString()!;
            await client.Tool(StatusTool, start with { elementId = elementId });
            Assert.Equal(prior + 1, Count());
            await client.Tool("disconnect", new { targetId });
            for (int i = 0; i < 100 && Count() != prior; i++) await Task.Delay(10);
            Assert.Equal(prior, Count());
        });
    }

    private sealed class DoubleWidth : StackPanel
    {
        public new static readonly DependencyProperty WidthProperty = DependencyProperty.Register(
            "Width", typeof(double), typeof(DoubleWidth), new PropertyMetadata(20d));
    }

    [WpfFact]
    public async Task BindingStatusRequiresAnUnambiguousPropertyAndPreservesTheExactOwner()
    {
        var panel = new DoubleWidth();
        var left = new StatusRoot();
        var right = new StatusRoot();
        panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Branch.Amount") { Source = left });
        panel.SetBinding(DoubleWidth.WidthProperty, new Binding("Branch.Amount") { Source = right });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var options = new { targetId, elementId, propertyName = "Width" };
            var ambiguous = await client.Tool(StatusTool, options, false);
            Assert.Equal("AmbiguousProperty", ambiguous.GetProperty("code").GetString());
            var start = options with { propertyName = "DoubleWidth.Width" };
            var key = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            left.Set(null);
            var read = new { targetId, elementId, start.propertyName, subscriptionId = key, action = "read" };
            Assert.Equal(0, (await client.Tool(StatusTool, read)).GetProperty("lastSequence").GetInt64());
            right.Set(null);
            var report = await client.Tool(StatusTool, read with { action = "stop" });
            Assert.Equal(1, report.GetProperty("lastSequence").GetInt64());
            Assert.Equal("PathError", report.GetProperty("current").GetString());
            Assert.Equal(start.propertyName, report.GetProperty("propertyName").GetString());
        });
    }

    [WpfFact]
    public async Task BindingStatusFollowsRegisteredPropertiesWithoutDisclosingValues()
    {
        var panel = new StackPanel();
        var source = new StatusRoot();
        panel.SetBinding(FrameworkElement.TagProperty,
            new Binding("Branch.Amount") { Source = source, FallbackValue = "HiddenFallback" });
        panel.SetBinding(Grid.RowProperty, new Binding("Branch.Missing") { Source = source, FallbackValue = 1 });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var start = new { targetId, elementId, propertyName = "Tag" };
            int reads = source.Reads;
            var key = (await client.Tool(StatusTool, start)).GetProperty("subscriptionId").GetString();
            Assert.Equal(reads, source.Reads);
            source.Set(new object());
            var args = new { targetId, elementId, start.propertyName, subscriptionId = key, action = "stop" };
            var page = await client.Tool(StatusTool, args);
            Assert.Equal("PathError", page.GetProperty("current").GetString());
            Assert.DoesNotContain("HiddenFallback", page.GetRawText());
            var attached = await client.Tool(StatusTool, start with { propertyName = "Grid.Row" });
            Assert.True(attached.GetProperty("initialUsingFallback").GetBoolean());
            Assert.Equal("PathError", attached.GetProperty("initial").GetString());
        });
    }
}
