using System.Runtime.CompilerServices;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class RetentionCohortTests
{
    [Theory]
    [InlineData(99, 100, "belowThreshold")]
    [InlineData(100, 100, "potential")]
    [InlineData(101, 100, "potential")]
    [InlineData(2, 3, "belowThreshold")]
    [InlineData(2, 2, "potential")]
    public void OnlyDistinctEndedSourcesCountAfterACollection(int count, int threshold, string expected)
    {
        int cycle = 42;
        var log = new RetentionCohort(() => cycle);
        List<object> keep = [];
        for (int n = 0; n < count; n++)
        {
            var source = new object();
            var binding = new object();
            keep.Add(source);
            keep.Add(binding);
            log.Sample(source, binding, new object(), true);
        }
        var active = new object();
        log.Sample(active, new object(), new object(), true);
        var before = log.Report(threshold);
        Assert.Equal(count, before.Pending);
        Assert.Equal("inconclusive", before.Finding);
        Assert.Empty(before.Candidates);
        cycle++;
        var after = log.Report(threshold);
        Assert.True(after.Valid(threshold));
        Assert.Equal(expected, after.Finding);
        Assert.Equal(count + 1, after.Distinct);
        Assert.Equal(count, after.Ended);
        Assert.Equal(count, after.Surviving);
        Assert.Equal(count, after.Associated);
        Assert.Equal(expected == "potential" ? Enumerable.Range(1, count) : [], after.Candidates);
        GC.KeepAlive(keep);
    }

    [Fact]
    public void ReturningToASourceRestartsItsCollectionWindow()
    {
        int cycle = 2;
        var log = new RetentionCohort(() => cycle);
        var source = new object();
        var binding = new object();
        for (int i = 0; i < 120; i++)
        {
            log.Sample(source, binding, new object(), true);
            log.Empty();
            cycle++;
        }
        Assert.Equal(1, log.Report(1).Distinct);
        Assert.Equal("potential", log.Report(1).Finding);
        log.Sample(source, binding, new object(), true);
        Assert.Equal(0, log.Report(1).Ended);
        log.Empty();
        Assert.Equal(1, log.Report(1).Pending);
        cycle++;
        Assert.Equal("potential", log.Report(1).Finding);
        GC.KeepAlive(source);
        GC.KeepAlive(binding);
    }

    [Fact]
    public void ASharedDefinitionOrTheApplicationsCacheIsNotEvidence()
    {
        int cycle = 1;
        var log = new RetentionCohort(() => cycle);
        var first = new object();
        var second = new object();
        var shared = new object();
        var expression = new object();
        log.Sample(first, shared, expression, false);
        log.Sample(second, shared, new object(), false);
        cycle++;
        var result = log.Report(1);
        Assert.Equal(1, result.Surviving);
        Assert.Equal(1, result.Expressions);
        Assert.Equal(0, result.Associated);
        Assert.Equal("belowThreshold", result.Finding);
        GC.KeepAlive(first);
        GC.KeepAlive(expression);
        GC.KeepAlive(shared);
    }

    [Fact]
    public void AnOverflowOrUnreadableSampleMakesTheResultInconclusive()
    {
        int cycle = 10;
        var log = new RetentionCohort(() => cycle);
        var retained = new object[513];
        var definitions = new object[513];
        for (int n = 0; n < retained.Length; n++)
            log.Sample(retained[n] = new object(), definitions[n] = new object(), new object(), true);
        log.Skip();
        cycle++;
        var result = log.Report(1);
        Assert.True(result.Valid(1));
        Assert.Equal(2, result.Skipped);
        Assert.Equal(512, result.Distinct);
        Assert.Equal("inconclusive", result.Finding);
        Assert.Empty(result.Candidates);
        GC.KeepAlive(retained);
        GC.KeepAlive(definitions);
    }

    [Fact]
    public void ACollectionBeforeTheEndWasObservedCannotCloseTheWindow()
    {
        int cycle = 8;
        var log = new RetentionCohort(() => cycle);
        var source = SampleOne(log);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
        Assert.False(source.IsAlive);
        cycle++;
        log.Empty();
        Assert.Equal("inconclusive", log.Report(1).Finding);
        cycle++;
        Assert.Equal(1, log.Report(1).Collected);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SampleOne(RetentionCohort log)
    {
        var row = new object();
        log.Sample(row, new object(), new object(), true);
        return new(row);
    }

    [Fact]
    public void TheMonitorDoesNotKeepTheSourceDefinitionOrExpressionAlive()
    {
        var log = new RetentionCohort();
        var references = Create(log);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true);
        Assert.All(references, reference => Assert.False(reference.IsAlive));
        Assert.Equal(1, log.Report(1).Collected);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] Create(RetentionCohort log)
    {
        object row = new(), binding = new(), expression = new();
        log.Sample(row, binding, expression, true);
        log.Empty();
        return [new(row), new(binding), new(expression)];
    }
}
