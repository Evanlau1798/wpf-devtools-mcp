using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class NumberReadTests
{
    [StaTheory]
    [InlineData("unmarked")]
    [InlineData("no-observation")]
    [InlineData("cancelled")]
    [InlineData("new-row")]
    [InlineData("obscured")]
    [InlineData("withdrawn")]
    [InlineData("layout-invalidated")]
    public void IneligibleReadsDoNotExecuteTheGetter(string reason)
    {
        using var screen = new Example(reason == "unmarked" ? "Order.Other" : "Order.Total");
        if (reason != "no-observation")
        {
            var info = screen.Session.InspectText(screen.Id);
            Assert.Equal(reason != "unmarked", info!.SourceReadAvailable);
        }
        var replacement = new Order();
        if (reason == "new-row") screen.Amount.DataContext = new { Order = replacement };
        if (reason is "obscured" or "withdrawn") screen.Amount.Opacity = 0;
        if (reason == "withdrawn")
        {
            Assert.False(screen.Session.InspectText(screen.Id)?.SourceReadAvailable ?? false);
            screen.Amount.Opacity = 1;
        }
        if (reason == "layout-invalidated")
        {
            screen.Amount.OpacityMask = System.Windows.Media.Brushes.Transparent;
            Assert.False(screen.Session.InspectText(screen.Id)!.SourceReadAvailable);
            screen.Amount.OpacityMask = null;
        }
        if (reason == "cancelled")
            Assert.Throws<OperationCanceledException>(() => screen.Session.ReadNumber(screen.Id, new(true)));

        int before = screen.Row.Reads, other = replacement.Reads;
        var result = screen.Session.ReadNumber(screen.Id, default);
        Assert.Null(result.Value);
        Assert.True(result.Status is "Unsupported" or "StaleElement");
        Assert.Equal(before, screen.Row.Reads);
        Assert.Equal(other, replacement.Reads);
    }

    [StaFact]
    public void ThrowingGetterCannotLeakOrRunTwice()
    {
        using var screen = new Example();
        int before = screen.Row.Reads;
        Assert.True(screen.Session.InspectText(screen.Id)!.SourceReadAvailable);
        screen.Row.Callback = () => throw new InvalidOperationException("fixture-exception");
        var failure = screen.Session.ReadNumber(screen.Id, default);
        Assert.Equal("GetterFailed", failure.Status);
        Assert.Null(failure.Value);
        Assert.DoesNotContain("fixture-exception", System.Text.Json.JsonSerializer.Serialize(failure));
        Assert.Equal("SourceReadConsumed", screen.Session.ReadNumber(screen.Id, default).Status);
        Assert.Equal(before + 1, screen.Row.Reads);
        Assert.Equal("125", screen.Session.InspectText(screen.Id)!.VisibleText);
    }

    [StaFact]
    public void ReentrantCallCannotConsumeTheSameReadTwice()
    {
        using var screen = new Example();
        var session = screen.Session;
        var id = screen.Id;
        Assert.True(session.InspectText(id)!.SourceReadAvailable);
        var before = screen.Row.Reads;
        string? nested = null;
        screen.Row.Callback = () =>
        {
            screen.Row.Callback = null;
            nested = session.ReadNumber(id, default).Status;
        };
        Assert.Equal(125m, session.ReadNumber(id, default).Value);
        Assert.Equal("SourceReadConsumed", nested);
        Assert.Equal(before + 1, screen.Row.Reads);
    }

    [StaFact]
    public void IfTheGetterReplacesTheRowItCannotSupplyTheNewValue()
    {
        using var screen = new Example();
        Assert.True(screen.Session.InspectText(screen.Id)!.SourceReadAvailable);
        screen.Row.Callback = () => screen.Amount.DataContext = new { Order = new Order() };
        var result = screen.Session.ReadNumber(screen.Id, default);
        Assert.Equal("StaleElement", result.Status);
        Assert.Null(result.Value);
    }

    [StaFact]
    public void SourceReadExpiresAfterOneMinuteWithoutBlockingBasicReads()
    {
        using var screen = new Example();
        var clock = new TestClock();
        var expression = screen.Amount.GetBindingExpression(TextBlock.TextProperty)!;
        var selection = new BindingSelection(expression, clock);
        var window = Window.GetWindow(screen.Amount);
        int before = screen.Row.Reads;
        Assert.True(selection.Read(window, screen.Amount)!.SourceReadAvailable);
        clock.Now = clock.TimestampFrequency * 60;
        Assert.Equal("Unsupported", selection.ReadNumber(window, screen.Amount, default).Status);
        Assert.Equal(before, screen.Row.Reads);
        Assert.Equal("125", selection.Read(window, screen.Amount)!.VisibleText);
    }

    private sealed class TestClock : TimeProvider
    {
        public long Now;
        public override long GetTimestamp() => Now;
    }

    private sealed class Order
    {
        internal Action? Callback;
        internal int Reads;
        [InspectableNumber]
        public int Total { get { Reads++; Callback?.Invoke(); return 125; } }
        public int Other { get { Reads++; return 219; } }
    }

    private sealed class Example : IDisposable
    {
        internal readonly Order Row = new();
        internal readonly TextBlock Amount = new() { Name = "Amount" };
        internal readonly WindowInspection Session;
        internal readonly string Id;
        private readonly Window window = new()
        {
            Width = 240, Height = 140, Top = -10000, Left = -10000, ShowActivated = false, ShowInTaskbar = false
        };

        public Example(string path = "Order.Total")
        {
            Amount.DataContext = new { Order = Row };
            Amount.SetBinding(TextBlock.TextProperty, new Binding(path));
            window.Content = Amount;
            window.Show();
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Session = new(window);
            Id = Assert.Single(Session.Summarize(SummaryKind.BoundText).Elements).ElementId;
        }

        public void Dispose() => window.Close();
    }
}
