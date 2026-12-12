using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed class TextSelectionTests
{
    [StaTheory]
    [InlineData("clip")]
    [InlineData("mask")]
    [InlineData("hidden")]
    [InlineData("zero")]
    [InlineData("long")]
    [InlineData("transparent")]
    [InlineData("trimmed")]
    [InlineData("ancestor")]
    public void NonVisibleOrOversizedValuesStayOutOfReports(string reason)
    {
        using var screen = new Screen();
        var field = screen.Field;
        var root = screen.Root;
        switch (reason)
        {
            case "clip": field.Clip = new RectangleGeometry(new Rect(0, 0, 2, 2)); break;
            case "mask": root.OpacityMask = Brushes.Transparent; break;
            case "hidden": root.Visibility = Visibility.Hidden; break;
            case "zero": field.Width = 0; break;
            case "long":
                field.FontSize = 6;
                field.TextWrapping = TextWrapping.Wrap;
                screen.Row.Order = new Item(new string('x', 257));
                break;
            case "transparent": field.Foreground = Brushes.Transparent; break;
            case "trimmed":
                field.Width = 12;
                field.TextTrimming = TextTrimming.CharacterEllipsis;
                screen.Row.Order = new Item("Sensitive suffix");
                break;
            case "ancestor": root.Clip = new RectangleGeometry(new Rect(0, 0, 1, 1)); break;
        }
        screen.Flush();
        var summary = screen.Session.Summarize(SummaryKind.BoundText);
        if (reason == "hidden")
        {
            Assert.Empty(summary.Elements);
            return;
        }
        var id = Assert.Single(summary.Elements).ElementId;
        var result = screen.Session.InspectText(id);
        Assert.NotNull(result);
        Assert.Null(result.VisibleText);
        Assert.Equal(reason == "long" ? "Unavailable" : "LayoutUnavailable", result.TextState);
    }

    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnresolvedBindingOffersOnlyOneDescriptionEvenWhenTheSameViewModelSwitchesRows(bool beforeFirstRead)
    {
        using var screen = new Screen();
        var first = new Item("125");
        var second = new Item("219");
        screen.Row.Order = first;
        screen.Field.SetBinding(TextBlock.TextProperty, new Binding("Order.Ttoal") { FallbackValue = "Private" });
        screen.Flush();
        var binding = screen.Field.GetBindingExpression(TextBlock.TextProperty)!;
        Assert.Equal(BindingStatus.PathError, binding.Status);
        var unresolved = binding.ResolvedSource;
        Assert.NotSame(first, unresolved);
        string id = screen.Select();
        if (beforeFirstRead) ChangeRow();

        var reads = screen.Row.Reads;
        var info = screen.Session.InspectText(id);
        Assert.NotNull(info);
        Assert.Equal("PathError", info.BindingStatus);
        Assert.Equal("Order.Ttoal", info.BindingPath);
        Assert.Null(info.VisibleText);
        Assert.False(info.SourceReadAvailable);
        Assert.False(info.SourceEvaluated);
        Assert.Equal(reads, screen.Row.Reads);
        if (!beforeFirstRead) ChangeRow();

        Assert.Null(screen.Session.InspectText(id));
        Assert.Equal("UnresolvedSource", info.TextState);
        Assert.Equal("PathError", screen.Session.InspectText(screen.Select())!.BindingStatus);

        void ChangeRow()
        {
            screen.Row.Order = second;
            screen.Flush();
            Assert.Same(binding, screen.Field.GetBindingExpression(TextBlock.TextProperty));
            Assert.NotSame(second, binding.ResolvedSource);
            Assert.Same(unresolved, binding.ResolvedSource);
            Assert.Equal("Private", screen.Field.Text);
        }
    }

    [StaFact]
    public void UnresolvedBindingCannotBecomeAValueReadWhenTheSourceAppears()
    {
        using var screen = new Screen();
        screen.Row.Order = null;
        screen.Flush();
        var info = screen.Session.InspectText(screen.Select());
        Assert.NotNull(info);
        Assert.Null(info.VisibleText);
        Assert.Equal("UnresolvedSource", info.TextState);
        var id = screen.Select();
        screen.Row.Order = new Item("219");
        screen.Flush();
        Assert.Null(screen.Session.InspectText(id));
        Assert.Equal("219", screen.Session.InspectText(screen.Select())!.VisibleText);
    }

    [StaFact]
    public void ReplacingFinalSourceOnTheSameViewModelInvalidatesTheSelection()
    {
        using var screen = new Screen();
        string id = screen.Select();
        screen.Row.Order = new Item("219");
        screen.Flush();
        Assert.Null(screen.Session.InspectText(id));
        Assert.Equal("219", screen.Session.InspectText(screen.Select())!.VisibleText);
    }

    [StaFact]
    public void ReplacingTheBindingEvenOnTheSameRowInvalidatesTheSelection()
    {
        using var screen = new Screen();
        string id = screen.Select();
        screen.Field.SetBinding(TextBlock.TextProperty, new Binding("Order.Total"));
        Assert.Null(screen.Session.InspectText(id));
    }

    [StaFact]
    public void EmptyAndNullSourcesAreNotDiagnosedAsAPathTypo()
    {
        using var screen = new Screen();
        screen.Row.Order = new Item("");
        screen.Flush();
        var result = screen.Session.InspectText(screen.Select());
        Assert.Equal("Active", result!.BindingStatus);
        Assert.Equal("", result.VisibleText);
        screen.Row.Order = null;
        screen.Flush();
        result = screen.Session.InspectText(screen.Select());
        Assert.Equal("Order.Total", result!.BindingPath);
        Assert.Null(result.VisibleText);
        Assert.False(result.SourceEvaluated);
    }

    [StaFact]
    public void UnknownExpressionsDoNotExposeIndexKeysOrText()
    {
        using var screen = new Screen();
        screen.Field.DataContext = new Dictionary<string, string> { ["privateKey"] = "privateValue" };
        screen.Field.SetBinding(TextBlock.TextProperty, new Binding("[privateKey]"));
        screen.Flush();
        var result = screen.Session.InspectText(screen.Select());
        Assert.Equal("UnsupportedPath", result!.TextState);
        Assert.Null(result.BindingPath);
        Assert.Null(result.VisibleText);
    }

    [StaFact]
    public void CancellingAFieldReadDiscardsOnlyThatSelection()
    {
        using var screen = new Screen();
        string id = screen.Select();
        Assert.Throws<OperationCanceledException>(() => screen.Session.InspectText(id, new CancellationToken(true)));
        Assert.Null(screen.Session.InspectText(id));
        Assert.Equal("125", screen.Session.InspectText(screen.Select())!.VisibleText);
    }

    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActiveBindingAloneDoesNotProveThatTheQueueTextWasUpdated(bool notifyCorrectProperty)
    {
        using var screen = new Screen();
        var queue = new QueueStatus();
        screen.Field.DataContext = queue;
        screen.Field.SetBinding(TextBlock.TextProperty, new Binding(nameof(queue.Message)));
        screen.Flush();
        var id = screen.Select();
        for (int count = 0; count <= 2; count++)
        {
            if (count > 0) queue.Enqueue(notifyCorrectProperty);
            screen.Flush();
            var report = screen.Session.InspectText(id);
            Assert.Equal("Active", report!.BindingStatus);
            Assert.Equal(count, queue.Count);
            Assert.Equal($"Queued {count}", queue.Message);
            Assert.Equal(notifyCorrectProperty ? queue.Message : "Queued 0", report.VisibleText);
            Assert.False(report.SourceEvaluated);
        }
    }

    private sealed class QueueStatus : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public int Count { get; private set; }
        public string Message => $"Queued {Count}";
        public void Enqueue(bool notifyCorrectProperty)
        {
            Count++;
            PropertyChanged?.Invoke(this, new(notifyCorrectProperty ? nameof(Message) : nameof(Count)));
        }
    }

    private sealed record Item(string Total);

    private sealed class Model : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public int Reads { get; private set; }
        public Item? Order
        {
            get { Reads++; return field; }
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new(nameof(Order)));
            }
        } = new("125");
    }

    private sealed class Screen : IDisposable
    {
        internal readonly TextBlock Field = new() { Name = "Value" };
        internal readonly Model Row = new();
        internal readonly Border Root = new();
        internal readonly WindowInspection Session;
        private readonly Window window = new()
        {
            Width = 280, Height = 160, ShowActivated = false, ShowInTaskbar = false, Top = -10000, Left = -10000
        };

        public Screen()
        {
            Field.DataContext = Row;
            Field.SetBinding(TextBlock.TextProperty, new Binding("Order.Total"));
            Root.Child = Field;
            window.Content = Root;
            window.Show();
            Flush();
            Session = new(window);
        }

        internal void Flush()
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        internal string Select() => Assert.Single(Session.Summarize(SummaryKind.BoundText).Elements).ElementId;

        public void Dispose() => window.Close();
    }
}
