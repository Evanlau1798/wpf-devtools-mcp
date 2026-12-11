using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class ButtonInspectionTests
{
    [StaTheory]
    [InlineData("Save", 0)]
    [InlineData("Inner", 1)]
    [InlineData("Outer", 2)]
    public void LocatesTheExplicitRestrictionWithoutEvaluatingCommands(string name, int depth)
    {
        using var app = new Screen();
        FrameworkElement source = name switch
        {
            "Save" => app.Save,
            "Inner" => app.Inner,
            _ => app.Outer
        };
        source.IsEnabled = false;
        app.Window.UpdateLayout();
        Assert.True(app.Save.IsLoaded);
        Assert.False(app.Save.IsEnabled);
        var before = app.Command.Calls;
        app.Window.UpdateLayout();
        Assert.Equal(before, app.Command.Calls);

        var report = ButtonInspection.Read(app.Window, app.Save);

        Assert.Equal(before, app.Command.Calls);
        Assert.False(report.CommandEvaluated);
        Assert.Equal(ObservationStatus.Observed, report.Status);
        var blocker = Assert.Single(report.Path, row => row.LocalValue == false);
        Assert.Equal(name, blocker.Name);
        Assert.Equal(depth, blocker.Depth);
        Assert.Equal(BaseValueSource.Local, blocker.Source);
        Assert.False(blocker.Effective);
        Assert.True(report.Path[^1].Effective);
        Assert.All(report.Path.Take(depth), row =>
        {
            Assert.True(row.IsCoerced);
            Assert.False(row.Effective);
            Assert.Null(row.LocalValue);
        });
    }

    [StaFact]
    public void ShowsBothLocalRestrictionsAndRechecksAfterStateChanges()
    {
        using var app = new Screen();
        app.Inner.IsEnabled = app.Outer.IsEnabled = false;
        var first = ButtonInspection.Read(app.Window, app.Save);
        Assert.Equal(new[] { "Inner", "Outer" }, first.Path.Where(v => v.LocalValue == false).Select(v => v.Name));

        app.Outer.IsEnabled = app.Inner.IsEnabled = true;
        var after = ButtonInspection.Read(app.Window, app.Save);
        Assert.True(Assert.Single(after.Path).Effective);
        Assert.False(after.CommandEvaluated);
    }

    [StaFact]
    public void ATrueLocalValueCanBeCoercedByAnAncestor()
    {
        using var app = new Screen();
        app.Save.IsEnabled = true;
        app.Inner.IsEnabled = false;
        var report = ButtonInspection.Read(app.Window, app.Save);
        Assert.True(report.Path[0].LocalValue);
        Assert.False(report.Path[0].Effective);
        Assert.True(report.Path[0].IsCoerced);
        Assert.False(report.Path[1].LocalValue);
    }

    [StaFact]
    public void ExpressionIsNotReportedAsALiteralAndSourceIsNotReevaluated()
    {
        using var app = new Screen();
        var data = new Source();
        app.Inner.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(Source.Enabled)) { Source = data });
        app.Window.UpdateLayout();
        Assert.False(app.Save.IsEnabled);
        int reads = data.Reads;

        var report = ButtonInspection.Read(app.Window, app.Save);

        Assert.Equal(reads, data.Reads);
        Assert.True(report.Path[1].IsExpression);
        Assert.Null(report.Path[1].LocalValue);
        Assert.Equal(BaseValueSource.Local, report.Path[1].Source);
    }

    [StaFact]
    public void StyleIsEvidenceNotALocalAssignment()
    {
        using var app = new Screen();
        app.Inner.Style = new Style(typeof(Grid)) { Setters = { new Setter(UIElement.IsEnabledProperty, false) } };
        var report = ButtonInspection.Read(app.Window, app.Save);
        Assert.False(report.Path[1].Effective);
        Assert.Equal(BaseValueSource.Style, report.Path[1].Source);
        Assert.Null(report.Path[1].LocalValue);
    }

    [StaFact]
    public void ACommandCanDisableAButtonWithoutALocalAssignment()
    {
        using var app = new Screen(false);
        Assert.False(app.Save.IsEnabled);
        var before = app.Command.Calls;
        var report = ButtonInspection.Read(app.Window, app.Save);
        Assert.False(report.CommandEvaluated);
        Assert.False(report.Path[0].Effective);
        Assert.DoesNotContain(report.Path, row => row.LocalValue == false);
        Assert.Equal(before, app.Command.Calls);
    }

    [StaFact]
    public void RejectsWrongWindowAndDetachedInstancesWithoutReturningData()
    {
        using var app = new Screen();
        using var other = new Screen();
        var wrong = ButtonInspection.Read(other.Window, app.Save);
        Assert.Equal(ObservationStatus.StaleTarget, wrong.Status);
        Assert.Empty(wrong.Path);

        app.Inner.Children.Clear();
        app.Inner.Children.Add(new Button { Name = "Save" });
        app.Window.UpdateLayout();
        var detached = ButtonInspection.Read(app.Window, app.Save);
        Assert.Equal(ObservationStatus.StaleTarget, detached.Status);
        Assert.Empty(detached.Path);
    }

    [StaFact]
    public void ReportsIncompleteEvidenceWhenTheCauseIsOutsideTheBudget()
    {
        using var app = new Screen();
        app.Inner.Children.Clear();
        Grid parent = app.Inner;
        for (int i = 0; i < 40; i++)
        {
            var child = new Grid();
            parent.Children.Add(child);
            parent = child;
        }
        parent.Children.Add(app.Save);
        app.Outer.IsEnabled = false;
        app.Window.UpdateLayout();
        var report = ButtonInspection.Read(app.Window, app.Save);
        Assert.Equal(ObservationStatus.Incomplete, report.Status);
        Assert.Equal(32, report.Path.Count);
        Assert.DoesNotContain(report.Path, row => row.LocalValue == false);
    }

    [StaFact]
    public void CurrentValueIsNotReportedAsAnExplicitLocalAssignment()
    {
        using var app = new Screen();
        app.Inner.SetCurrentValue(UIElement.IsEnabledProperty, false);
        var report = ButtonInspection.Read(app.Window, app.Save);
        Assert.True(report.Path[1].IsCurrent);
        Assert.False(report.Path[1].Effective);
        Assert.Null(report.Path[1].LocalValue);
    }

    [StaFact]
    public void AWorkerThreadCannotInspectDispatcherObjects()
    {
        using var app = new Screen();
        Exception? error = null;
        var worker = new Thread(() =>
        {
            error = Record.Exception(() => ButtonInspection.Read(app.Window, app.Save));
        }) { IsBackground = true };
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.IsType<InvalidOperationException>(error);
    }

    private sealed class Screen : IDisposable
    {
        public readonly Grid Inner = new() { Name = "Inner" };
        public readonly Grid Outer = new() { Name = "Outer" };
        public readonly Button Save = new() { Name = "Save" };
        public readonly Window Window = new()
        {
            Width = 180, Height = 120, ShowActivated = false, ShowInTaskbar = false,
            Left = -10000, Top = -10000
        };
        public readonly Counter Command;

        public Screen(bool canExecute = true)
        {
            Command = new Counter(canExecute);
            Save.CommandParameter = "selected-order";
            Save.Command = Command;
            Inner.Children.Add(Save);
            Outer.Children.Add(Inner);
            Window.Content = Outer;
            Window.Show();
            Window.UpdateLayout();
        }

        public void Dispose() => Window.Close();
    }

    private sealed class Counter(bool allowed) : ICommand
    {
        public int Calls { get; private set; }
        public bool CanExecute(object? parameter) { Calls++; return allowed && parameter is "selected-order"; }
        public void Execute(object? parameter) => throw new InvalidOperationException("Unexpected execution");
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }

    private sealed class Source
    {
        public int Reads { get; private set; }
        public bool Enabled { get { Reads++; return false; } }
        public override string ToString() => throw new InvalidOperationException("Unexpected formatting");
    }
}
