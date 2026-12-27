using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class PendingWidth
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

    [WpfTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BindingStatusObservesPendingWithoutRepeatingAsyncWork(bool replace)
    {
        var panel = new StackPanel { Width = 100 };
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var pending = new PendingWidth();
            try
            {
                var expression = panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Amount")
                {
                    Source = pending, Mode = BindingMode.OneWay, IsAsync = true, FallbackValue = 100d
                });
                await pending.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(BindingStatus.AsyncRequestPending, expression.Status);
                var start = await client.Tool(StatusTool, new { targetId, elementId, propertyName = "Width" });
                Assert.Equal("AsyncRequestPending", start.GetProperty("initial").GetString());
                Assert.True(start.GetProperty("initialUsingFallback").GetBoolean());
                Assert.Equal(100, panel.Width);
                var subscriptionId = start.GetProperty("subscriptionId").GetString();
                var stop = new { targetId, elementId, subscriptionId, action = "stop", propertyName = "Width" };
                if (replace)
                {
                    panel.Width = 130;
                    pending.Finish.SetResult(180);
                    Assert.Equal("StaleSubscription", (await client.Tool(StatusTool, stop, false)).GetProperty("code").GetString());
                    Assert.Equal(130, panel.Width);
                }
                else
                {
                    pending.Finish.SetResult(100);
                    for (int i = 0; i < 250 && expression.Status != BindingStatus.Active; i++) await Task.Delay(15);
                    Assert.Equal(BindingStatus.Active, expression.Status);
                    var result = await client.Tool(StatusTool, stop);
                    var change = Assert.Single(result.GetProperty("changes").EnumerateArray());
                    Assert.Equal("Active", change.GetProperty("bindingStatus").GetString());
                    Assert.False(change.GetProperty("usingFallback").GetBoolean());
                    Assert.False(result.GetProperty("currentUsingFallback").GetBoolean());
                    Assert.Equal(100, panel.Width);
                }
                Assert.Equal(1, Volatile.Read(ref pending.Reads));
            }
            finally { pending.Finish.TrySetResult(100); }
        });
    }
}
