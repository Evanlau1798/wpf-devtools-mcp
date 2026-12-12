using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class ValidationModel : INotifyDataErrorInfo
    {
        internal int Reads, Checks, Queries, Comparisons, Formats;
        private volatile object[] issues = [];
        public string Title { get { Reads++; return "SyntheticSecret"; } set => throw new InvalidOperationException(); }
        public bool HasErrors { get { Checks++; return issues.Length > 0; } }
        public IEnumerable GetErrors(string? propertyName)
        {
            Queries++;
            return propertyName == nameof(Title) ? issues : Array.Empty<object>();
        }
        public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;
        internal void Change(int count)
        {
            issues = Enumerable.Range(0, count).Select(_ => new Issue(this)).ToArray();
            ErrorsChanged?.Invoke(this, new(nameof(Title)));
        }
        internal (int, int, int, int, int) Counts() => (Reads, Checks, Queries, Comparisons, Formats);

        internal sealed class Issue(ValidationModel model)
        {
            public override bool Equals(object? other) { model.Comparisons++; return ReferenceEquals(this, other); }
            public override int GetHashCode() => 1;
            public override string ToString() { model.Formats++; return "SyntheticSecret"; }
        }
    }

    [WpfFact]
    public async Task ValidationScanSeparatesFieldErrorsFromPathFailuresAndUncommittedEdits()
    {
        var model = new ValidationModel();
        var edit = new TextBox { Name = "Field", DataContext = model };
        var expression = (BindingExpression)edit.SetBinding(TextBox.TextProperty,
            new Binding("Title") { UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
        var missing = (BindingExpression)edit.SetBinding(FrameworkElement.TagProperty, new Binding("Ttile"));
        var sibling = new TextBlock { Name = "Other", DataContext = model };
        var other = sibling.SetBinding(TextBlock.TextProperty, new Binding("Title") { ValidatesOnNotifyDataErrors = false });
        var password = new PasswordBox { Name = "SyntheticSecret" };
        var hidden = password.SetBinding(FrameworkElement.TagProperty, new Binding("Title") { Source = model });
        var panel = new StackPanel { Children = { edit, sibling, password } };
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId = id, depth = 1 });
            var elementId = tree.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            Assert.NotNull(elementId);
            var rule = new ExceptionValidationRule();
            Validation.MarkInvalid(other, new ValidationError(rule, other, "SyntheticSecret", new Exception("SyntheticSecret")));
            Validation.MarkInvalid(hidden, new ValidationError(rule, hidden, "SyntheticSecret", null));
            await Task.Run(() => model.Change(2));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(2, Validation.GetErrors(edit).Count);
            Assert.Equal(BindingStatus.PathError, missing.Status);
            var before = model.Counts();
            var all = await client.Tool("get_validation_errors", new { targetId });
            Assert.Equal("window", all.GetProperty("scope").GetString());
            Assert.Equal("Unobserved", all.GetProperty("pendingValidation").GetString());
            Assert.True(all.GetProperty("skippedBranches").GetInt32() >= 1);
            Assert.DoesNotContain("SyntheticSecret", all.GetRawText());
            var errors = all.GetProperty("errors").EnumerateArray().ToArray();
            Assert.Equal(3, errors.Length);
            Assert.Equal("ExceptionValidationRule", Assert.Single(errors, e => e.GetProperty("name").GetString() == "Other")
                .GetProperty("rule").GetString());
            var field = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Equal("element", field.GetProperty("scope").GetString());
            Assert.Equal(1, field.GetProperty("visited").GetInt32());
            Assert.False(field.GetProperty("sourceEvaluated").GetBoolean());
            Assert.Equal(2, field.GetProperty("errors").GetArrayLength());
            Assert.All(field.GetProperty("errors").EnumerateArray(), error =>
            {
                Assert.Equal("Field", error.GetProperty("name").GetString());
                Assert.Equal("", error.GetProperty("location").GetString());
                Assert.Equal("Binding", error.GetProperty("origin").GetString());
                Assert.Equal("NotifyDataErrorValidationRule", error.GetProperty("rule").GetString());
                Assert.Equal("System.Windows.Controls.TextBox.Text", error.GetProperty("qualifiedProperty").GetString());
                Assert.Equal(0, error.GetProperty("partIndex").GetInt32());
                Assert.Equal(expression.Status.ToString(), error.GetProperty("bindingStatus").GetString());
            });
            Assert.Equal(before, model.Counts());
            await Task.Run(() => model.Change(0));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Empty(Validation.GetErrors(edit));
            edit.Text = "SyntheticSecretEdit";
            Assert.True(expression.IsDirty);
            var cleared = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Empty(cleared.GetProperty("errors").EnumerateArray());
            Assert.DoesNotContain("SyntheticSecret", cleared.GetRawText());
            var issues = cleared.GetProperty("bindingIssues").EnumerateArray().ToArray();
            Assert.Contains(issues, e => e.GetProperty("status").GetString() == "PathError" &&
                e.GetProperty("qualifiedProperty").GetString()!.EndsWith(".Tag", StringComparison.Ordinal));
            Assert.Contains(issues, e => e.GetProperty("isDirty").GetBoolean() &&
                e.GetProperty("qualifiedProperty").GetString()!.EndsWith(".Text", StringComparison.Ordinal));
            Assert.True(expression.IsDirty);
            edit.DataContext = new ValidationModel();
            await Task.Run(() => model.Change(1));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var stale = await client.Tool("get_validation_errors", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            var current = await client.Tool("get_validation_errors", new { targetId });
            Assert.Equal("Other", Assert.Single(current.GetProperty("errors").EnumerateArray()).GetProperty("name").GetString());
        });
    }

    private sealed class FormRule : ValidationRule
    {
        public int Calls;
        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            Calls++;
            return new(false, "SyntheticSecret");
        }
    }

    [WpfFact]
    public async Task ValidationScanRetainsGroupsAndCompositeBranchesWithoutTrustingAnUnrelatedExpression()
    {
        var rule = new FormRule();
        var group = new BindingGroup { ValidationRules = { rule } };
        var form = new StackPanel { Name = "Form", BindingGroup = group };
        var row = new TextBlock { Name = "Row", DataContext = new ValidationModel() };
        var multi = (MultiBindingExpression)row.SetBinding(TextBlock.TextProperty, new MultiBinding
        {
            StringFormat = "{0} {1}", Bindings = { new Binding("Title"), new Binding("Title") }
        });
        var unrelated = form.SetBinding(FrameworkElement.TagProperty, new Binding("Name") { Source = form });
        var edit = row.SetBinding(FrameworkElement.TagProperty, new Binding("Title"));
        form.Children.Add(row);
        await WithPropertyTarget(form, async (client, targetId, elementId) =>
        {
            Assert.False(group.ValidateWithoutUpdate());
            var second = multi.BindingExpressions[1];
            Validation.MarkInvalid(second, new ValidationError(new ExceptionValidationRule(), second));
            Validation.MarkInvalid(edit, new ValidationError(new DataErrorValidationRule(), unrelated));
            Assert.Single(Validation.GetErrors(form));
            Assert.Equal(2, Validation.GetErrors(row).Count);
            var prior = rule.Calls;
            var one = await client.Tool("get_validation_errors", new { targetId, elementId });
            var grouped = Assert.Single(one.GetProperty("errors").EnumerateArray());
            Assert.Equal("BindingGroup", grouped.GetProperty("origin").GetString());
            Assert.Equal("FormRule", grouped.GetProperty("rule").GetString());
            var window = await client.Tool("get_validation_errors", new { targetId });
            Assert.DoesNotContain("SyntheticSecret", window.GetRawText());
            var entries = window.GetProperty("errors").EnumerateArray().ToArray();
            Assert.Equal(3, entries.Length);
            var branch = Assert.Single(entries, e => e.GetProperty("rule").GetString() == "ExceptionValidationRule");
            Assert.Equal(2, branch.GetProperty("partIndex").GetInt32());
            Assert.Equal("System.Windows.Controls.TextBlock.Text", branch.GetProperty("qualifiedProperty").GetString());
            var unknown = Assert.Single(entries, e => e.GetProperty("rule").GetString() == "DataErrorValidationRule");
            Assert.Equal("Unknown", unknown.GetProperty("origin").GetString());
            Assert.False(unknown.TryGetProperty("qualifiedProperty", out var value) && value.ValueKind != JsonValueKind.Null);
            Assert.Equal(prior, rule.Calls);
        });
    }

    [WpfFact]
    public async Task ValidationScanEnforcesLimitsAndKeepsTheConnectionUsable()
    {
        var model = new ValidationModel();
        var form = new StackPanel { Name = "Form", DataContext = model };
        form.SetBinding(FrameworkElement.TagProperty, new Binding("Title"));
        await WithPropertyTarget(form, async (client, targetId, elementId) =>
        {
            var invalid = await client.Tool("get_validation_errors", new { targetId, elementId = "" }, success: false);
            Assert.Equal("InvalidElement", invalid.GetProperty("code").GetString());
            var typo = await client.Tool("get_validation_errors", new { targetId, elementID = elementId }, success: false);
            Assert.Equal("UnknownArgument", typo.GetProperty("code").GetString());
            model.Change(65);
            Assert.Equal(65, Validation.GetErrors(form).Count);
            var failed = await client.Tool("get_validation_errors", new { targetId }, success: false);
            Assert.Equal("ValidationLimit", failed.GetProperty("code").GetString());
            Assert.False(failed.TryGetProperty("errors", out _));
            model.Change(64);
            var ok = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Equal(64, ok.GetProperty("errors").GetArrayLength());
            model.Change(0);
            for (int i = 0; i < 65; i++)
            {
                var child = new TextBlock { Name = "Missing" + i };
                child.SetBinding(FrameworkElement.TagProperty, new Binding("Typo"));
                form.Children.Add(child);
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var limit = await client.Tool("get_validation_errors", new { targetId }, success: false);
            Assert.Equal("ValidationLimit", limit.GetProperty("code").GetString());
            Assert.False(limit.TryGetProperty("bindingIssues", out _));
            var narrowed = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Empty(narrowed.GetProperty("errors").EnumerateArray());
        });
    }

    [WpfFact]
    public void ValidationScanValidatesWireScopeAndHonorsCancellation()
    {
        var window = CreateWindow();
        try
        {
            var id = Guid.NewGuid().ToString("N");
            Assert.Throws<OperationCanceledException>(() => new WindowInspection(window)
                .Diagnose("validation", null, new(null, true), new CancellationToken(true)));
            Assert.False(new PropertyQuery("Text").Valid("validation", id));
            Assert.False(new PropertyQuery(null, true).Valid("validation", id));
            Assert.False(new PropertyQuery(null).Valid("validation", null));
            Assert.True(new PropertyQuery(null).Valid("validation", id));
            Assert.True(new PropertyQuery(null, true).Valid("validation", null));
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task ValidationScanRejectsOversizedWireDataWithoutDroppingTheNextResponse()
    {
        var issue = new BindingIssue("", "TextBox", "First", new string('寬', 510), 0, "PathError", false, null);
        var scan = new BindingScan(1, 64, 0, 0, [], "wpf-registered", new([], Enumerable.Repeat(issue, 64).ToArray()));
        var first = new InspectionResponse(5, Guid.NewGuid(), Property: new(Scan: scan));
        var second = new InspectionResponse(6, first.TargetId, Property: new(Scan: scan with { Validation = new([], []) }));
        using var pipe = new System.IO.MemoryStream();
        await InspectionProtocol.WriteAsync(pipe, first, default);
        await InspectionProtocol.WriteAsync(pipe, second, default);
        pipe.Position = 0;
        var failed = await InspectionProtocol.ReadAsync<InspectionResponse>(pipe, default);
        Assert.Equal("ValidationLimit", failed.Property!.Error);
        Assert.Null(failed.Property.Scan);
        var next = await InspectionProtocol.ReadAsync<InspectionResponse>(pipe, default);
        Assert.Equal(second.Id, next.Id);
        Assert.Empty(next.Property!.Scan!.Validation!.BindingIssues);
    }

    private sealed class AsyncValue
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ManualResetEventSlim Release = new(false);
        internal int Calls;
        public string Value
        {
            get
            {
                Interlocked.Increment(ref Calls);
                Started.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(45))) throw new TimeoutException();
                return "SyntheticSecret";
            }
        }
    }

    [WpfFact]
    public async Task ValidationScanObservesPendingRetrievalAndInactivePriorityWithoutReportingValidationErrors()
    {
        var source = new AsyncValue();
        var text = new TextBlock { Name = "AsyncField" };
        var asyncBinding = text.SetBinding(TextBlock.TextProperty, new Binding("Value") { Source = source, IsAsync = true });
        var priority = new PriorityBinding { Bindings = { new Binding("Typo"), new Binding("Title") } };
        var form = new StackPanel { Name = "Form", DataContext = new ValidationModel(), Children = { text } };
        form.SetBinding(FrameworkElement.TagProperty, priority);
        try
        {
            await WithPropertyTarget(form, async (client, targetId, id) =>
            {
                await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(BindingStatus.AsyncRequestPending, asyncBinding.Status);
                var result = await client.Tool("get_validation_errors", new { targetId });
                Assert.Empty(result.GetProperty("errors").EnumerateArray());
                var issues = result.GetProperty("bindingIssues").EnumerateArray().ToArray();
                Assert.Contains(issues, issue => issue.GetProperty("name").GetString() == "AsyncField" &&
                    issue.GetProperty("status").GetString() == "AsyncRequestPending");
                Assert.Contains(issues, issue => issue.GetProperty("name").GetString() == "Form" &&
                    issue.GetProperty("status").GetString() == "PathError" &&
                    !issue.GetProperty("activeChild").GetBoolean());
                source.Release.Set();
                await Until(() => text.Text == "SyntheticSecret");
                Assert.Equal(BindingStatus.Active, asyncBinding.Status);
                var done = await client.Tool("get_validation_errors", new { targetId });
                Assert.DoesNotContain("AsyncRequestPending", done.GetRawText());
                Assert.DoesNotContain("SyntheticSecret", done.GetRawText());
                Assert.Equal(1, source.Calls);
            });
        }
        finally { source.Release.Set(); }
    }

    [Fact]
    public async Task ValidationScanRetainsPublishedErrorsOnVisualsWithoutCatalogProperties()
    {
        // Keep the deliberately nonstandard DP registration in a separate WPF process.
        await using var client = new Client();
        await client.Initialize();
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        string path = Path.Join(here.Parent!.Parent!.Parent!.Parent!.FullName, "WpfDevTools.Tests.TestApp",
            "bin", here.Parent.Name, here.Name, "WpfDevTools.Tests.TestApp.exe");
        using var app = Process.Start(new ProcessStartInfo(path, "catalog") { UseShellExecute = false })!;
        Process? selection = null;
        try
        {
            await Until(() => { app.Refresh(); return app.MainWindowHandle != 0; });
            selection = SelectProject(client, path);
            await Until(() => Enabled(app.Id));
            var session = await client.Tool("connect", new { processId = app.Id, windowHandle = app.MainWindowHandle.ToInt64() });
            var targetId = session.GetProperty("targetId").GetString();
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "DrawingVisual" });
            var elementId = Assert.Single(tree.GetProperty("nodes").EnumerateArray()).GetProperty("elementId").GetString();
            Assert.NotNull(elementId);
            var all = await client.Tool("get_validation_errors", new { targetId });
            Assert.Equal("wpf-catalog", all.GetProperty("coverage").GetString());
            var published = Assert.Single(all.GetProperty("errors").EnumerateArray());
            Assert.Equal("DrawingVisual", published.GetProperty("type").GetString());
            Assert.Equal("Unknown", published.GetProperty("origin").GetString());

            var read = await client.Invoke("tools/call", new { name = "get_validation_errors", arguments = new { targetId, elementId } });
            var field = read.GetProperty("structuredContent");
            Assert.True(field.GetProperty("success").GetBoolean(), field.GetRawText());
            Assert.False(read.GetProperty("isError").GetBoolean());
            Assert.Equal("wpf-catalog", field.GetProperty("coverage").GetString());
            Assert.Equal("PropertyRegistryUnavailable", field.GetProperty("coverageReason").GetString());
            Assert.Equal(0, field.GetProperty("checkedProperties").GetInt32());
            Assert.Empty(field.GetProperty("bindingIssues").EnumerateArray());
            var error = Assert.Single(field.GetProperty("errors").EnumerateArray());
            Assert.Equal("Unknown", error.GetProperty("origin").GetString());
            Assert.Equal("ExceptionValidationRule", error.GetProperty("rule").GetString());
            Assert.Equal("", error.GetProperty("location").GetString());
            Assert.DoesNotContain("SyntheticSecret", read.GetRawText());
            var unsupported = await client.Tool("get_bindings", new { targetId, elementId }, success: false);
            Assert.Equal("UnsupportedProperty", unsupported.GetProperty("code").GetString());
            Assert.True(app.CloseMainWindow());
            await selection.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
        finally
        {
            if (selection is { HasExited: false }) selection.Kill();
            selection?.Dispose();
            if (!app.HasExited) app.Kill();
        }
    }

    private sealed class FailingTransfer : IValueConverter
    {
        internal int Reads, Writes, Conversions;
        internal bool Reject = true;
        public string Value
        {
            get { Reads++; return "SyntheticSecretValue"; }
            set
            {
                Writes++;
                if (Reject) throw new InvalidOperationException("SyntheticSecretException");
            }
        }

        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Conversions++;
            return Reject ? DependencyProperty.UnsetValue : value;
        }

        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    [WpfFact]
    public async Task ValidationScanSeparatesSourceAndTargetTransferFailuresAndObservesRecovery()
    {
        var model = new FailingTransfer();
        var field = new TextBox { Name = "Transfer", DataContext = model };
        var source = field.SetBinding(TextBox.TextProperty, new Binding("Value")
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
            ValidatesOnExceptions = true
        });
        var target = field.SetBinding(FrameworkElement.TagProperty, new Binding("Value")
        {
            Converter = model, FallbackValue = "SyntheticSecretFallback"
        });
        var panel = new StackPanel { Children = { field } };
        await WithPropertyTarget(panel, async (client, targetId, id) =>
        {
            var tree = await client.Tool("get_visual_tree", new { targetId, filter = "TextBox" });
            var elementId = Assert.Single(tree.GetProperty("nodes").EnumerateArray()).GetProperty("elementId").GetString();
            field.Text = "SyntheticSecretEdit";
            source.UpdateSource();
            Assert.Equal(BindingStatus.UpdateSourceError, source.Status);
            Assert.Equal(BindingStatus.UpdateTargetError, target.Status);
            Assert.Single(Validation.GetErrors(field));
            var before = (model.Reads, model.Writes, model.Conversions);
            var result = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.DoesNotContain("SyntheticSecret", result.GetRawText());
            var errors = result.GetProperty("errors").EnumerateArray();
            var error = Assert.Single(errors);
            Assert.Equal("ExceptionValidationRule", error.GetProperty("rule").GetString());
            Assert.Equal("UpdateSourceError", error.GetProperty("bindingStatus").GetString());
            var issues = result.GetProperty("bindingIssues").EnumerateArray().ToArray();
            Assert.Equal(2, issues.Length);
            foreach (var expression in new[] { source, target })
            {
                var issue = Assert.Single(issues, entry => entry.GetProperty("status").GetString() == expression.Status.ToString());
                Assert.Equal(0, issue.GetProperty("partIndex").GetInt32());
                Assert.Equal("Transfer", issue.GetProperty("name").GetString());
                Assert.Equal(expression.TargetProperty.OwnerType.FullName + "." + expression.TargetProperty.Name,
                    issue.GetProperty("qualifiedProperty").GetString());
            }
            Assert.Equal(before, (model.Reads, model.Writes, model.Conversions));

            model.Reject = false;
            field.Text = "SyntheticSecretRetry";
            source.UpdateSource();
            target.UpdateTarget();
            Assert.Equal(BindingStatus.Active, source.Status);
            Assert.Equal(BindingStatus.Active, target.Status);
            before = (model.Reads, model.Writes, model.Conversions);
            var recovered = await client.Tool("get_validation_errors", new { targetId, elementId });
            Assert.Empty(recovered.GetProperty("errors").EnumerateArray());
            Assert.Empty(recovered.GetProperty("bindingIssues").EnumerateArray());
            Assert.Equal(before, (model.Reads, model.Writes, model.Conversions));
        });
    }
}
