using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class BindingRow : INotifyPropertyChanged
    {
        internal double Stored = 12;
        internal int Reads, Writes;
        internal bool Notify;
        public event PropertyChangedEventHandler? PropertyChanged;
        public double Width
        {
            get { Reads++; return Stored; }
            set
            {
                Writes++;
                Stored = value;
                if (Notify) PropertyChanged?.Invoke(this, new(nameof(Width)));
            }
        }
    }

    private sealed class DirectionProbe : IValueConverter
    {
        internal int Reads, Writes;
        internal bool Skip;
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Reads++;
            return Skip ? Binding.DoNothing : value;
        }
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture)
        {
            Writes++;
            return Skip ? Binding.DoNothing : value;
        }
    }

    [WpfTheory]
    [InlineData("rebind")]
    [InlineData("row-returned")]
    [InlineData("recursive")]
    [InlineData("requery")]
    [InlineData("changed-direction")]
    [InlineData("different-property")]
    public async Task BindingUpdateRefusesOldOrMismatchedRequests(string mode)
    {
        var row = new BindingRow();
        var panel = new StackPanel { DataContext = row };
        void Bind() => panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Width")
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit
        });
        Bind();
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            const string name = "FrameworkElement.Width";
            var page = await client.Tool("get_bindings", new { targetId, elementId, propertyName = name });
            var updateId = page.GetProperty("toSourceId").GetString()!;
            Assert.NotEqual(updateId, page.GetProperty("toTargetId").GetString());
            if (mode == "rebind") Bind();
            if (mode == "row-returned")
            {
                panel.DataContext = new BindingRow();
                panel.DataContext = row;
            }
            if (mode is "recursive" or "requery")
            {
                var next = await client.Tool("get_bindings",
                    new { targetId, elementId, propertyName = name, recursive = mode == "recursive" });
                if (mode == "recursive")
                    Assert.False(next.TryGetProperty("toSourceId", out var key) && key.ValueKind == JsonValueKind.String);
            }
            panel.SetCurrentValue(FrameworkElement.WidthProperty, 52d);
            int reads = row.Reads;
            var failed = await client.Tool("force_binding_update", new
            {
                targetId, elementId, updateId,
                direction = mode == "changed-direction" ? "toTarget" : "toSource",
                propertyName = mode == "different-property" ? "Height" : name
            }, false);
            Assert.Equal("StaleUpdate", failed.GetProperty("code").GetString());
            Assert.Equal((12d, 0, reads), (row.Stored, row.Writes, row.Reads));
            Assert.Equal(52d, panel.Width);
        });
    }

    [WpfFact]
    public async Task BindingUpdateOffersOnlyTheSupportedDirections()
    {
        var row = new BindingRow();
        var panel = new StackPanel { DataContext = row };
        panel.SetBinding(FrameworkElement.WidthProperty, new Binding("Width") { Mode = BindingMode.OneWay });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            var scan = await client.Tool("get_bindings", new { targetId, elementId });
            Assert.False(scan.TryGetProperty("toTargetId", out var scanKey) && scanKey.ValueKind == JsonValueKind.String);
            const string propertyName = "Width";
            var page = await client.Tool("get_bindings", new { targetId, elementId, propertyName });
            Assert.False(page.TryGetProperty("toSourceId", out var key) && key.ValueKind == JsonValueKind.String);
            var updateId = page.GetProperty("toTargetId").GetString();
            Assert.NotNull(updateId);
            var denied = await client.Tool("force_binding_update",
                new { targetId, elementId, propertyName, direction = "toSource", updateId }, false);
            Assert.Equal("StaleUpdate", denied.GetProperty("code").GetString());
            Assert.Equal(0, row.Writes);
        });
    }

    [Fact]
    public void BindingUpdateRequiresMatchingRequestAndIsolatedWireShape()
    {
        var directions = BindingDirections.Create(false, true);
        var update = new BindingUpdateRequest("Value", "toSource", directions.ToSourceId!);
        var request = new WinUiMessage(1, 7, Guid.NewGuid(), Guid.NewGuid(), "updateBinding",
            Generation: 1, Update: update);
        bool Valid(WinUiMessage m, bool enabled = true) =>
            m.ValidRequest(false, elementsAvailable: true, dataAvailable: true, updatesAvailable: enabled);
        Assert.True(Valid(request));
        Assert.False(Valid(request, false));
        Assert.False(Valid(request with { Update = update with { Direction = "toTarget" } }));
        Assert.False(Valid(request with { ModelRead = new(update.UpdateId, "Value") }));
        Assert.False(Valid(request with { Method = "viewModel" }));
        Assert.False(Valid(request with { ModelCursor = update.UpdateId }));
        var done = update.Report("Returned");
        var reply = request with { Update = null, Updated = done };
        Assert.True(reply.ValidResponse(request));
        Assert.False((reply with { Updated = done with { Request = update with { Direction = "toTarget" } } })
            .ValidResponse(request));
        Assert.False((reply with { Updated = done with { HasValidationError = false } }).ValidResponse(request));
        Assert.False((reply with { Updated = done with { Invocation = "Transferred" } }).ValidResponse(request));
        Assert.False((reply with { Reading = new("GetterFailed") }).ValidResponse(request));
        Assert.False((reply with { Generation = 2 }).ValidResponse(request));
        Assert.False((reply with { Update = update }).ValidResponse(request));
        Assert.False((reply with { BindingUpdates = true }).ValidResponse(request));
    }

    private sealed class UpdatePanel : StackPanel
    {
        public static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
            "Amount", typeof(double), typeof(UpdatePanel),
            new FrameworkPropertyMetadata(24d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
        public double Amount
        {
            get => (double)GetValue(AmountProperty);
            set => SetValue(AmountProperty, value);
        }
    }

    [WpfTheory]
    [InlineData("Width", BindingMode.Default, true, false)]
    [InlineData("Amount", BindingMode.Default, true, true)]
    [InlineData("Width", BindingMode.OneTime, true, false)]
    [InlineData("Amount", BindingMode.OneWayToSource, false, true)]
    public async Task BindingUpdateResolvesPropertyDefaultsAndOneDirectionModes(string propertyName, BindingMode mode,
        bool target, bool source)
    {
        var row = new BindingRow();
        var panel = new UpdatePanel { DataContext = row };
        var dp = propertyName == "Amount" ? UpdatePanel.AmountProperty : FrameworkElement.WidthProperty;
        panel.SetBinding(dp, new Binding("Width") { Mode = mode, UpdateSourceTrigger = UpdateSourceTrigger.Explicit });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            if (source) panel.SetCurrentValue(dp, 40d);
            else row.Stored = 40;
            row.Reads = row.Writes = 0;
            var page = await client.Tool("get_bindings", new { targetId, elementId, propertyName });
            Assert.Equal(target, page.TryGetProperty("toTargetId", out var read) && read.ValueKind == JsonValueKind.String);
            Assert.Equal(source, page.TryGetProperty("toSourceId", out var write) && write.ValueKind == JsonValueKind.String);
            Assert.Equal((0, 0), (row.Reads, row.Writes));
            var updated = await client.Tool("force_binding_update", new
            {
                targetId, elementId, propertyName, direction = source ? "toSource" : "toTarget",
                updateId = source ? write.GetString() : read.GetString()
            });
            Assert.Equal("Returned", updated.GetProperty("invocation").GetString());
            Assert.Equal(40d, (double)panel.GetValue(dp));
            Assert.Equal(40d, row.Stored);
            Assert.Equal(source ? 1 : 0, row.Writes);
        });
    }

    [WpfFact]
    public async Task BindingUpdatePreservesValidationEvidenceWhenTheApiReturned()
    {
        var model = new FailingTransfer();
        var panel = new StackPanel { DataContext = model };
        var expression = panel.SetBinding(FrameworkElement.TagProperty, new Binding("Value")
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
            ValidatesOnExceptions = true
        });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            panel.SetCurrentValue(FrameworkElement.TagProperty, "SyntheticSecretEdit");
            var page = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Tag" });
            var args = new
            {
                targetId, elementId, propertyName = "Tag", direction = "toSource",
                updateId = page.GetProperty("toSourceId").GetString()
            };
            var reply = await client.Tool("force_binding_update", args, false);
            Assert.DoesNotContain("SyntheticSecret", reply.GetRawText());
            Assert.Equal("Returned", reply.GetProperty("invocation").GetString());
            Assert.Equal("BindingUpdateError", reply.GetProperty("code").GetString());
            Assert.Equal("UpdateSourceError", reply.GetProperty("bindingStatus").GetString());
            Assert.True(reply.GetProperty("hasValidationError").GetBoolean());
            Assert.Equal("Unknown", reply.GetProperty("transfer").GetString());
            Assert.Equal(BindingStatus.UpdateSourceError, expression.Status);
            Assert.Single(Validation.GetErrors(panel));
            var again = await client.Tool("force_binding_update", args, false);
            Assert.Equal("StaleUpdate", again.GetProperty("code").GetString());
            Assert.Equal(1, model.Writes);
        });
    }

    [Fact]
    public async Task BindingUpdateIsAnExplicitHostAction()
    {
        await using var client = new Client();
        await client.Initialize();
        var tools = (await client.Invoke("tools/list", new { })).GetProperty("tools");
        var update = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == "force_binding_update");
        var flags = update.GetProperty("annotations");
        Assert.False(flags.TryGetProperty("readOnlyHint", out var safe) && safe.GetBoolean());
        Assert.False(flags.TryGetProperty("idempotentHint", out var retry) && retry.GetBoolean());
        Assert.False(flags.TryGetProperty("destructiveHint", out var reversible) && !reversible.GetBoolean());
        var required = update.GetProperty("inputSchema").GetProperty("required").EnumerateArray()
            .Select(k => k.GetString()).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "direction", "elementId", "propertyName", "targetId", "updateId" }, required);
        Assert.False(InspectionProtocol.IsPassiveRead("updateBinding"));
        Assert.True(InspectionProtocol.SupportsAttach("updateBinding"));
    }

    [WpfTheory]
    [InlineData("toTarget", false, false)]
    [InlineData("toTarget", true, false)]
    [InlineData("toSource", false, false)]
    [InlineData("toSource", false, true)]
    [InlineData("toSource", true, false)]
    public async Task BindingUpdateOnlyRequestsOneExpressionAndDoesNotInferTransfer(
        string direction, bool skip, bool notify)
    {
        var row = new BindingRow { Notify = notify };
        var panel = new StackPanel { DataContext = row };
        var mirror = new Border();
        panel.Children.Add(mirror);
        var converter = new DirectionProbe();
        var expression = panel.SetBinding(FrameworkElement.WidthProperty,
            new Binding("Width") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit,
                Converter = converter });
        mirror.SetBinding(FrameworkElement.WidthProperty, new Binding("Width") { Mode = BindingMode.OneWay });
        await WithPropertyTarget(panel, async (client, targetId, elementId) =>
        {
            bool toTarget = direction == "toTarget";
            if (toTarget) row.Stored = 40;
            else panel.SetCurrentValue(FrameworkElement.WidthProperty, 45d);
            row.Reads = row.Writes = converter.Reads = converter.Writes = 0;
            converter.Skip = skip;
            const string propertyName = "Width";
            var page = await client.Tool("get_bindings", new { targetId, elementId, propertyName });
            Assert.Single(page.GetProperty("bindings").EnumerateArray());
            Assert.Equal((0, 0, 0, 0), (row.Reads, row.Writes, converter.Reads, converter.Writes));
            Assert.True(page.TryGetProperty(direction + "Id", out var id) && id.ValueKind == JsonValueKind.String);
            string updateId = id.GetString()!;
            var args = new { targetId, elementId, propertyName, direction, updateId };
            var reply = await client.Tool("force_binding_update", args);
            Assert.Equal("Returned", reply.GetProperty("invocation").GetString());
            Assert.Equal("Unknown", reply.GetProperty("transfer").GetString());
            Assert.Equal("Unknown", reply.GetProperty("otherEffects").GetString());
            Assert.Equal("Active", reply.GetProperty("bindingStatus").GetString());
            Assert.False(reply.GetProperty("hasValidationError").GetBoolean());
            var again = await client.Tool("force_binding_update", args, false);
            Assert.Equal("StaleUpdate", again.GetProperty("code").GetString());
            Assert.Equal(toTarget ? 40 : skip ? 12 : 45, row.Stored);
            Assert.Equal(toTarget ? skip ? 12 : 40 : 45, panel.Width);
            Assert.Equal(notify ? 45 : 12, mirror.Width);
            Assert.Same(expression, panel.GetBindingExpression(FrameworkElement.WidthProperty));
            Assert.Equal(toTarget ? 1 : skip ? 0 : notify ? 2 : 1, row.Reads);
            Assert.Equal(!toTarget && !skip ? 1 : 0, row.Writes);
            Assert.Equal(toTarget || !skip ? 1 : 0, converter.Reads);
            Assert.Equal(toTarget ? 0 : 1, converter.Writes);
        });
    }
}
