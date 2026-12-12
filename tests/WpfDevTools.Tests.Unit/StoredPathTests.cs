using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    private sealed class PathModel : INotifyPropertyChanged, IValueConverter
    {
        public int Reads, Comparisons, Formats, Conversions;
        public object Output = "PrivateTarget";
        private object? order;
        public object? Order { get { Reads++; return order; } }
        public void Replace(object? next)
        {
            order = next;
            PropertyChanged?.Invoke(this, new(nameof(Order)));
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public override bool Equals(object? obj) { Comparisons++; return ReferenceEquals(obj, this); }
        public override int GetHashCode() => 1;
        public override string ToString() { Formats++; return "PrivateFormat"; }
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Conversions++;
            return Output;
        }
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class Invoice(PathModel model, CustomerRow? row)
    {
        public CustomerRow? Customer { get { model.Reads++; return row; } }
    }

    private sealed class CustomerRow(PathModel model, int? amount)
    {
        public int? Amount { get { model.Reads++; return amount; } }
    }

    [WpfFact]
    public async Task StoredPathEvidenceStopsAtFirstUnresolvedSourceEvenWithARetainedAccessor()
    {
        var model = new PathModel();
        var label = new TextBlock { Name = "Amount" };
        var panel = new StackPanel { DataContext = model, Children = { label } };
        model.Replace(new Invoice(model, new CustomerRow(model, 20)));
        label.SetBinding(TextBlock.TextProperty, new Binding("Order.Customer.Amount")
            { Mode = BindingMode.OneWay, Converter = model, FallbackValue = "PrivateTarget" });
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            var page = await client.Tool("get_visual_tree", new { targetId, elementId = root, depth = 1 });
            var elementId = page.GetProperty("nodes")[1].GetProperty("elementId").GetString();
            (int, int, int, int) Counts() => (model.Reads, model.Conversions, model.Comparisons, model.Formats);
            async Task<JsonElement> Inspect(int? firstGap)
            {
                Assert.Equal("PrivateTarget", label.Text);
                var before = Counts();
                var read = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "TextBlock.Text" });
                Assert.Equal(before, Counts());
                Assert.DoesNotContain("Private", read.GetRawText());
                var part = read.GetProperty("bindings")[0].GetProperty("parts")[0];
                Assert.Equal(firstGap.HasValue ? "PathError" : "Active", part.GetProperty("status").GetString());
                Assert.Equal("Stored", part.GetProperty("resolutionState").GetString());
                Assert.Equal(firstGap.HasValue, part.GetProperty("usingFallback").GetBoolean());
                var stages = part.GetProperty("pathSegments").EnumerateArray().ToArray();
                Assert.Equal(3, stages.Length);
                for (int i = 0; i < stages.Length; i++)
                {
                    Assert.Equal(new[] { "Order", "Customer", "Amount" }[i], stages[i].GetProperty("member").GetString());
                    var state = !firstGap.HasValue || i < firstGap ? "AccessorPresent" :
                        i == firstGap ? "Unresolved" : "Unconfirmed";
                    Assert.Equal(state, stages[i].GetProperty("state").GetString());
                    Assert.Equal(state == "AccessorPresent", stages[i].GetProperty("accessor").ValueKind == JsonValueKind.String);
                }
                return part;
            }

            Assert.True(model.Reads >= 3 && model.Conversions > 0);
            var active = await Inspect(null);
            model.Replace(null);
            var absent = await Inspect(1);
            model.Replace(new Invoice(model, null));
            await Inspect(2);
            model.Replace(new object());
            Assert.Equal(absent.GetRawText(), (await Inspect(1)).GetRawText());
            model.Replace(new Invoice(model, new CustomerRow(model, null)));
            Assert.Equal(active.GetRawText(), (await Inspect(null)).GetRawText());
            model.Replace(new Invoice(model, new CustomerRow(model, 22)));
            Assert.Equal(active.GetRawText(), (await Inspect(null)).GetRawText());
            label.SetBinding(TextBlock.TextProperty, new Binding("Ordre.Customer.Amount")
                { Converter = model, FallbackValue = "PrivateTarget" });
            var miss = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Text" });
            var steps = miss.GetProperty("bindings")[0].GetProperty("parts")[0]
                .GetProperty("pathSegments");
            Assert.Equal("Unresolved", steps[0].GetProperty("state").GetString());
            Assert.Equal("Unconfirmed", steps[1].GetProperty("state").GetString());
        });
    }

    [WpfFact]
    public async Task StoredPathEvidenceKeepsConverterFallbackSeparateFromPathErrors()
    {
        var model = new PathModel();
        var panel = new StackPanel { DataContext = model };
        var field = new TextBlock();
        panel.Children.Add(field);
        model.Replace(new Invoice(model, new CustomerRow(model, 20)));
        field.SetBinding(TextBlock.TextProperty, new Binding("Order.Customer.Amount")
            { Converter = model, FallbackValue = "PrivateTarget" });
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            var page = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            async Task<JsonElement> Read()
            {
                var before = (model.Reads, model.Conversions, model.Formats, model.Comparisons);
                var result = await client.Tool("get_bindings", new { targetId, elementId, propertyName = "Text" });
                Assert.Equal(before, (model.Reads, model.Conversions, model.Formats, model.Comparisons));
                Assert.DoesNotContain("Private", result.GetRawText());
                return result.GetProperty("bindings")[0].GetProperty("parts");
            }

            model.Output = DependencyProperty.UnsetValue;
            model.Replace(new Invoice(model, new CustomerRow(model, 25)));
            var failed = (await Read())[0];
            Assert.Equal("UpdateTargetError", failed.GetProperty("status").GetString());
            Assert.True(failed.GetProperty("usingFallback").GetBoolean());
            Assert.All(failed.GetProperty("pathSegments").EnumerateArray(), step =>
                Assert.Equal("AccessorPresent", step.GetProperty("state").GetString()));

            model.Output = Binding.DoNothing;
            model.Replace(new Invoice(model, new CustomerRow(model, 28)));
            var unchanged = (await Read())[0];
            Assert.Equal("Active", unchanged.GetProperty("status").GetString());
            Assert.False(unchanged.GetProperty("usingFallback").GetBoolean());
            Assert.Equal("PrivateTarget", field.Text);

            model.Output = "PrivateTarget";
            var priority = new PriorityBinding();
            priority.Bindings.Add(new Binding("Order.Missing"));
            priority.Bindings.Add(new Binding("Order.Customer.Amount") { Converter = model });
            field.SetBinding(TextBlock.TextProperty, priority);
            var parts = await Read();
            Assert.False(parts[1].GetProperty("activeChild").GetBoolean());
            Assert.Equal("Unavailable", parts[1].GetProperty("resolutionState").GetString());
            Assert.Empty(parts[1].GetProperty("pathSegments").EnumerateArray());
            Assert.True(parts[2].GetProperty("activeChild").GetBoolean());
            Assert.Equal("Stored", parts[2].GetProperty("resolutionState").GetString());
        });
    }

    [WpfFact]
    public async Task StoredPathEvidenceIsFocusedAndNeverReconstructsOneTimeInputsFromCurrentValues()
    {
        var model = new PathModel();
        var source = new Border { Width = 144 };
        var target = new TextBlock();
        target.SetBinding(TextBlock.TextProperty, new Binding("Width")
            { Source = source, Converter = model, Mode = BindingMode.OneTime });
        var panel = new StackPanel { Children = { source, target } };
        await WithPropertyTarget(panel, async (client, targetId, root) =>
        {
            source.Width = 173;
            var calls = model.Conversions;
            var scan = await client.Tool("get_bindings", new { targetId, elementId = root, recursive = true });
            var first = scan.GetProperty("bindings")[0].GetProperty("parts")[0];
            Assert.False(first.TryGetProperty("pathSegments", out var broad) && broad.ValueKind != JsonValueKind.Null);
            var page = await client.Tool("get_visual_tree", new { targetId, filter = "TextBlock" });
            var elementId = page.GetProperty("nodes")[0].GetProperty("elementId").GetString();
            var request = new { targetId, elementId, propertyName = "Text" };
            var details = await client.Tool("get_bindings", request);
            Assert.Equal(calls, model.Conversions);
            var resolution = details.GetProperty("bindings")[0].GetProperty("parts")[0].GetProperty("pathSegments");
            Assert.Equal("DependencyProperty", resolution[0].GetProperty("accessor").GetString());
            Assert.DoesNotContain("173", resolution.GetRawText());
            Assert.DoesNotContain("144", resolution.GetRawText());
            target.SetBinding(TextBlock.TextProperty, new Binding("[PrivateKey]") { Source = new Dictionary<string, string>() });
            var blocked = await client.Tool("get_bindings", request);
            Assert.DoesNotContain("PrivateKey", blocked.GetRawText());
            var part = blocked.GetProperty("bindings")[0].GetProperty("parts")[0];
            Assert.Equal("Withheld", part.GetProperty("pathState").GetString());
            Assert.False(part.TryGetProperty("pathSegments", out var hidden) && hidden.ValueKind != JsonValueKind.Null);
        });
    }
}
