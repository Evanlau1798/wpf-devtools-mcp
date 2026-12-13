using System.Collections.Concurrent;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class RenderStatsCleanupTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelBeforeOrAfterAttachNeverLeavesAListener(bool before)
    {
        var sample = new ControlledSampler();
        using var cancel = new CancellationTokenSource();
        Task<FrameReport?> pending = sample.Observe(cancel.Token);
        if (!before) sample.Advance();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(3)));
        while (sample.Queue.TryDequeue(out var next)) next();
        Assert.Equal(before ? 0 : 1, sample.Starts);
        Assert.Equal(sample.Starts, sample.Stops);
        Assert.Equal(0, sample.Counts);
    }

    [Fact]
    public async Task AStaleWindowAtCompletionDoesNotExposeTheSampleOrReadItsTree()
    {
        var sample = new ControlledSampler();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pending = sample.Observe(cancel.Token);
        sample.Advance();
        Assert.Equal(1, sample.Starts);
        sample.Available = false;
        while (sample.Queue.IsEmpty) await Task.Delay(10, cancel.Token);
        sample.Advance();
        Assert.Null(await pending);
        Assert.Equal(1, sample.Stops);
        Assert.Equal(0, sample.Counts);
    }

    private sealed class ControlledSampler : FrameSampler
    {
        internal int Starts, Stops, Counts;
        internal bool Available = true;
        internal readonly ConcurrentQueue<Action> Queue = new();
        internal void Advance()
        {
            Assert.True(Queue.TryDequeue(out var action));
            action();
        }
        protected override bool Sdk => false;
        protected override bool Current() => Available;
        protected override bool Enqueue(Action action) { Queue.Enqueue(action); return true; }
        protected override void Subscribe() { Starts++; Log!.Add(); }
        protected override void Unsubscribe() => Stops++;
        protected override FrameReport CountVisuals(FrameReport report, CancellationToken token)
        {
            Counts++;
            return report;
        }
    }
}
