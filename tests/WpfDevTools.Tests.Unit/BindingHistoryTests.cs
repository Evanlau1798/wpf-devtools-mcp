using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class TimelineOwner : INotifyPropertyChanged, IValueConverter
    {
        internal int Reads, Conversions, Formats;
        private object row = new Good();
        private sealed class Good
        {
            public string? Value => null;
        }

        public object Row
        {
            get { Reads++; return row; }
        }

        internal void Change(bool broken)
        {
            row = broken ? new object() : new Good();
            PropertyChanged?.Invoke(this, new(nameof(Row)));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public override string ToString() { Formats++; return "Unpublished"; }
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Conversions++;
            return value ?? "Unpublished";
        }

        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        internal (int, int, int) Counters => (Reads, Conversions, Formats);
    }

    [WpfFact]
    public async Task BindingHistoryDistinguishesATransientPathFailureFromALegalNull()
    {
        var source = new TimelineOwner();
        var field = new TextBlock { Name = "LiveValue", DataContext = source };
        var binding = (BindingExpression)field.SetBinding(TextBlock.TextProperty,
            new Binding("Row.Value") { Converter = source, FallbackValue = "Unpublished" });
        var other = new TextBlock { Name = "NotSelected", DataContext = source };
        var invalid = other.SetBinding(TextBlock.TextProperty, new Binding("Missing"));
        await WithPropertyTarget(new StackPanel { Children = { field, other } }, async (client, targetId, rootId) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var match = Assert.Single(tree.GetProperty("nodes").EnumerateArray(),
                node => node.GetProperty("name").GetString() == field.Name);
            string elementId = match.GetProperty("elementId").GetString()!;
            Assert.Equal(BindingStatus.Active, binding.Status);
            Assert.Equal(BindingStatus.PathError, invalid.Status);
            Assert.Equal("Unpublished", field.Text);
            var counters = source.Counters;
            var before = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Empty(before.GetProperty("bindingIssues").EnumerateArray());
            Assert.False(before.TryGetProperty("samples", out _));
            var observed = client.Tool("get_validation_errors", new { targetId, elementId, observe = true });
            await Task.Delay(250);
            Assert.Equal(counters, source.Counters);
            source.Change(true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(BindingStatus.PathError, binding.Status);
            Assert.Equal("Unpublished", field.Text);
            counters = source.Counters;
            await Task.Delay(440);
            Assert.Equal(counters, source.Counters);
            source.Change(false);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(BindingStatus.Active, binding.Status);
            Assert.Equal("Unpublished", field.Text);
            counters = source.Counters;
            var result = await observed;
            Assert.Equal(counters, source.Counters);
            Assert.DoesNotContain("Unpublished", result.GetRawText());
            Assert.DoesNotContain("NotSelected", result.GetRawText());
            Assert.Equal("element", result.GetProperty("scope").GetString());
            Assert.Equal("Unobserved", result.GetProperty("betweenSamples").GetString());
            Assert.False(result.GetProperty("sourceEvaluated").GetBoolean());
            var samples = result.GetProperty("samples").EnumerateArray().ToArray();
            Assert.Equal(6, samples.Length);
            Assert.Empty(samples[0].GetProperty("bindingIssues").EnumerateArray());
            Assert.Empty(samples[^1].GetProperty("bindingIssues").EnumerateArray());
            Assert.Empty(result.GetProperty("current").GetProperty("bindingIssues").EnumerateArray());
            double last = 0;
            foreach (var sample in samples)
            {
                Assert.True(sample.GetProperty("startMs").GetDouble() >= last);
                last = sample.GetProperty("endMs").GetDouble();
                Assert.True(last >= sample.GetProperty("startMs").GetDouble());
                Assert.Equal(0, sample.GetProperty("publishedErrorCount").GetInt32());
                Assert.Equal(0, sample.GetProperty("unresolvedExpressions").GetInt32());
            }
            Assert.Contains(samples, sample => sample.GetProperty("bindingIssues").EnumerateArray().Any(issue =>
                issue.GetProperty("status").GetString() == "PathError" &&
                issue.GetProperty("qualifiedProperty").GetString() == "System.Windows.Controls.TextBlock.Text"));
        });
    }

    [WpfFact]
    public async Task BindingHistoryRequiresOneStableSelectionAndNeverReturnsAStalePrefix()
    {
        var model = new ValidationModel();
        var field = new TextBox { DataContext = model, Name = "Published" };
        field.SetBinding(TextBox.TextProperty, new Binding("Title"));
        await WithPropertyTarget(new StackPanel { Children = { field } }, async (client, targetId, root) =>
        {
            var all = await client.Tool("get_validation_errors", new { targetId, observe = true }, false);
            Assert.Equal("InvalidElement", all.GetProperty("code").GetString());
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = root, depth = 1 });
            var elementId = tree.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            model.Change(1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Single(Validation.GetErrors(field));
            var before = model.Counts();
            var selection = new { targetId, elementId, observe = true };
            var observed = await client.Tool("get_validation_errors", selection);
            Assert.DoesNotContain("SyntheticSecret", observed.GetRawText());
            Assert.All(observed.GetProperty("samples").EnumerateArray(), sample =>
                Assert.Equal(1, sample.GetProperty("publishedErrorCount").GetInt32()));
            Assert.Equal(before, model.Counts());
            var changing = client.Tool("get_validation_errors", selection, false);
            await Task.Delay(260);
            field.DataContext = new ValidationModel();
            var failure = await changing;
            Assert.Equal("StaleElement", failure.GetProperty("code").GetString());
            Assert.False(failure.TryGetProperty("samples", out _));
            Assert.False(failure.TryGetProperty("current", out _));
            await client.Tool("ping", new { targetId });
        });
    }

    [WpfFact]
    public async Task BindingHistoryRejectsAnOversizedObservationWithoutReturningAPrefix()
    {
        var model = new ValidationModel();
        var field = new TextBox { DataContext = model };
        field.SetBinding(TextBox.TextProperty, new Binding("Title"));
        await WithPropertyTarget(new StackPanel { Children = { field } }, async (client, targetId, root) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = root, depth = 1 });
            var elementId = tree.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            model.Change(60);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(60, Validation.GetErrors(field).Count);
            var before = model.Counts();
            var tooMany = await client.Tool("get_validation_errors", new { targetId, elementId, observe = true }, false);
            Assert.Equal("ValidationLimit", tooMany.GetProperty("code").GetString());
            Assert.False(tooMany.TryGetProperty("samples", out _));
            var current = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Equal(60, current.GetProperty("errors").GetArrayLength());
            Assert.Equal(before, model.Counts());
        });
    }
}
