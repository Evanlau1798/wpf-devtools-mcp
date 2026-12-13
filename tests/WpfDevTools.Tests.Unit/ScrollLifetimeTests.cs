using System.Collections.Concurrent;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ScrollLifetimeTests
{
    [Fact]
    public async Task CompletedSelectionIsReleasedBeforeReturningToTheCaller()
    {
        var probe = new Probe { Inside = true };
        var result = probe.Run(CancellationToken.None);
        probe.Next();
        Assert.Equal("AlreadyVisible", (await result).Status);
        Assert.Equal(1, probe.Releases);
        Assert.Equal(0, probe.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationBeforeOrAfterTheFirstTurnNeverRequestsAgain(bool before)
    {
        var probe = new Probe();
        using var source = new CancellationTokenSource();
        var result = probe.Run(source.Token);
        if (!before) probe.Next();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        probe.Drain();
        Assert.Equal(before ? 0 : 1, probe.Requests);
        Assert.Equal(1, probe.Releases);
    }

    [Fact]
    public async Task DelayedScrollObservationDoesNotRestartItsWaitingBudget()
    {
        var probe = new Probe();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = probe.Run(stop.Token);
        probe.Next();
        Assert.Equal(1, probe.Requests);

        // A busy Dispatcher has already consumed the observation interval.
        await Task.Delay(850, stop.Token);
        probe.Next();
        var report = await result.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal("ScrollNotConfirmed", report.Status);
        Assert.Equal(1, probe.Releases);
        Assert.Equal(1, probe.Requests);
    }

    private sealed class Probe : ScrollAttempt
    {
        private readonly ConcurrentQueue<Action> queued = new();
        internal bool Inside { get; init; }
        internal int Releases { get; private set; }
        internal int Requests { get; private set; }
        internal void Next()
        {
            Assert.True(queued.TryDequeue(out var callback));
            callback();
        }

        internal void Drain()
        {
            while (queued.TryDequeue(out var callback)) callback();
        }

        protected override bool Enqueue(Action action) { queued.Enqueue(action); return true; }
        protected override string? Select() => null;
        protected override bool Current() => true;
        protected override ScrollPosition? Position() => new(0, 0, 40, 40, new(0, Inside ? 0 : 62, 12, 12), "dip");
        protected override void Request() => Requests++;
        protected override void Release() => Releases++;
    }
}
