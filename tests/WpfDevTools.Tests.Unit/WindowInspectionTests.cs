using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class WindowInspectionTests
{
    [StaFact]
    public void ARecycledButtonCannotExposeEvidenceFromItsNextRow()
    {
        using var screen = new Screen();
        var session = new WindowInspection(screen.Window);
        var selection = Assert.Single(session.Summarize().Elements);
        screen.First.DataContext = new Row();
        screen.First.IsEnabled = false;
        var report = session.InspectButton(selection.ElementId);
        Assert.Equal(ObservationStatus.StaleTarget, report.Status);
        Assert.Empty(report.Path);
    }

    [StaFact]
    public void DuplicateNamesAndIdenticalRowsHaveDifferentAddressesAndDistinctResults()
    {
        using var screen = new Screen();
        var second = new Button { Name = "Save", DataContext = new Row(), IsEnabled = false };
        screen.Root.Children.Add(second);
        screen.FinishLoading();
        Assert.True(second.IsLoaded);
        var session = new WindowInspection(screen.Window);
        var summary = session.Summarize();
        Assert.False(summary.Truncated);
        Assert.Equal(2, summary.Elements.Count);
        var first = summary.Elements[0];
        var last = summary.Elements[1];
        Assert.Equal("Save", first.Name);
        Assert.Equal(first.Name, last.Name);
        Assert.NotEqual(first.Location, last.Location);
        Assert.NotEqual(first.ElementId, last.ElementId);
        Assert.True(session.InspectButton(first.ElementId).Path[0].Effective);
        Assert.False(session.InspectButton(last.ElementId).Path[0].Effective);
    }

    [StaFact]
    public void NeverReadsContentOrListsAnotherWindowHiddenButtonsOrPasswordParts()
    {
        using var screen = new Screen();
        using var other = new Screen();
        other.First.Name = "OtherWindow";
        screen.Root.Children.Add(new PasswordBox { Name = "PasswordInput", Password = "synthetic" });
        screen.Root.Children.Add(new Button { Name = "Hidden", Visibility = Visibility.Hidden });
        screen.Root.Children.Add(new Button { Name = "Transparent", Opacity = 0 });
        screen.Root.Children.Add(new Button { Name = "OutsideScope", Visibility = Visibility.Collapsed });
        screen.First.Content = "PrivateLabel";
        screen.FinishLoading();
        var summary = new WindowInspection(screen.Window).Summarize();
        Assert.Equal("Save", Assert.Single(summary.Elements).Name);
        Assert.DoesNotContain("PrivateLabel", System.Text.Json.JsonSerializer.Serialize(summary));
    }

    [StaFact]
    public void ANewSnapshotOrDifferentSessionCannotReuseAnOldId()
    {
        using var screen = new Screen();
        var session = new WindowInspection(screen.Window);
        var old = Assert.Single(session.Summarize().Elements).ElementId;
        var current = Assert.Single(session.Summarize().Elements).ElementId;
        Assert.NotEqual(old, current);
        Assert.Empty(session.InspectButton(old).Path);
        var another = new WindowInspection(screen.Window);
        another.Summarize();
        Assert.Empty(another.InspectButton(current).Path);
        Assert.Equal(ObservationStatus.Observed, session.InspectButton(current).Status);
    }

    [StaTheory]
    [InlineData("hidden")]
    [InlineData("rename")]
    [InlineData("reorder")]
    [InlineData("replace")]
    [InlineData("close")]
    public void ChangedTargetsReturnNoEvidence(string mutation)
    {
        using var screen = new Screen();
        var session = new WindowInspection(screen.Window);
        var id = Assert.Single(session.Summarize().Elements).ElementId;
        switch (mutation)
        {
            case "hidden": screen.Root.Visibility = Visibility.Hidden; break;
            case "rename": screen.First.Name = "Next"; break;
            case "reorder": screen.Root.Children.Insert(0, new Border()); break;
            case "replace":
                screen.Root.Children.Clear();
                screen.Root.Children.Add(new Button { Name = "Save" });
                break;
            case "close": screen.Window.Close(); break;
        }
        var report = session.InspectButton(id);
        Assert.Equal(ObservationStatus.StaleTarget, report.Status);
        Assert.Empty(report.Path);
    }

    [StaFact]
    public void ACancelledRefreshInvalidatesThePriorSelection()
    {
        using var screen = new Screen();
        var session = new WindowInspection(screen.Window);
        var id = Assert.Single(session.Summarize().Elements).ElementId;
        Assert.Throws<OperationCanceledException>(() => session.Summarize(new CancellationToken(true)));
        Assert.Empty(session.InspectButton(id).Path);
    }

    [StaFact]
    public void ExplicitlyReportsTheSummaryLimit()
    {
        using var screen = new Screen();
        for (int i = 0; i < 70; i++)
            screen.Root.Children.Add(new Button { Name = $"Action{i}" });
        screen.FinishLoading();
        var summary = new WindowInspection(screen.Window).Summarize();
        Assert.True(summary.Truncated);
        Assert.Equal(64, summary.Elements.Count);
    }

    [StaFact]
    public void CancellationInvalidatesTheRequestedReferenceOnly()
    {
        using var screen = new Screen();
        screen.Root.Children.Add(new Button { Name = "Other" });
        screen.FinishLoading();
        var session = new WindowInspection(screen.Window);
        var elements = session.Summarize().Elements;
        string cancelled = elements[0].ElementId;
        Assert.Throws<OperationCanceledException>(() => session.InspectButton(cancelled, new CancellationToken(true)));

        var retried = session.InspectButton(cancelled);
        Assert.Equal(ObservationStatus.StaleTarget, retried.Status);
        Assert.Empty(retried.Path);
        Assert.Equal(ObservationStatus.Observed, session.InspectButton(elements[1].ElementId).Status);
    }

    private sealed class Row
    {
        public override bool Equals(object? other) => other is Row;
        public override int GetHashCode() => 0;
        public override string ToString() => throw new InvalidOperationException("Must not format the row");
    }

    private sealed class Screen : IDisposable
    {
        public Window Window { get; } = new()
        {
            Width = 240, Height = 120, ShowInTaskbar = false,
            ShowActivated = false, Left = -10000, Top = -10000
        };
        public Grid Root { get; } = new();
        public Button First { get; } = new() { Name = "Save", DataContext = new Row() };

        public Screen()
        {
            Root.Children.Add(First);
            Window.Content = Root;
            Window.Show();
            Window.UpdateLayout();
        }

        public void FinishLoading()
        {
            Window.UpdateLayout();
            Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }

        public void Dispose() => Window.Close();
    }
}
