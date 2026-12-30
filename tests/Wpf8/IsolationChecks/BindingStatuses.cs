using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

internal static partial class Program
{
    private static async Task CheckBindingStatuses(Grid parent,
        Func<string, string?, object?, Task<JsonElement>> send, bool checkExpiry)
    {
        var root = new StatusRoot();
        var converter = new StatusConverter();
        var button = new Button { Name = "BindingStatusProbe" };
        var declaration = new Binding("Branch.Amount")
        {
            Source = root, FallbackValue = 100d, Mode = BindingMode.OneWay, Converter = converter
        };
        button.SetBinding(FrameworkElement.WidthProperty, declaration);
        var other = new Button { Name = "OtherBindingStatusProbe" };
        var otherSource = new StatusRoot();
        other.SetBinding(FrameworkElement.WidthProperty,
            new Binding("Branch.Amount") { Source = otherSource, FallbackValue = 100d });
        parent.Children.Add(button);
        parent.Children.Add(other);
        try
        {
            parent.UpdateLayout();
            var key = await Select();
            var expression = Expression();
            int listeners = ListenerCount(expression);
            var reads = root.Reads;
            var calls = converter.Calls;
            var started = await Watch("start");
            string subscription = started.GetProperty("subscriptionId").GetString()!;
            Require(Status(started) == "started" && started.GetProperty("initial").GetString() == "Active");
            Require(!started.GetProperty("initialUsingFallback").GetBoolean() && Sequence(started) == 0);
            Require(root.Reads == reads && converter.Calls == calls && ListenerCount(expression) == listeners + 1);
            Require(Status(await Watch("start")) == "WatchActive");
            Require(Status(await Watch("read", subscription, 1)) == "InvalidSequence");
            otherSource.Set(new object());
            Require(other.GetBindingExpression(FrameworkElement.WidthProperty)!.Status == BindingStatus.PathError);
            Require(Sequence(await Watch("read", subscription)) == 0);
            root.Set(new object());
            Require(button.Width == 100 && Expression().Status == BindingStatus.PathError);
            root.Set(null);
            root.Set(new StatusLeaf(100));
            root.Set(new StatusLeaf(222));
            root.Set(new StatusLeaf(333));
            Require(button.Width == 100 && Expression().Status == BindingStatus.Active);
            var changed = await Watch("read", subscription);
            Require(changed.GetProperty("current").GetString() == "Active" && !changed.GetProperty("currentUsingFallback").GetBoolean());
            Require(Changes(changed).Select(x => x.GetProperty("bindingStatus").GetString()).SequenceEqual(
                new[] { "PathError", "PathError", "Active", "UpdateTargetError" }));
            Require(Changes(changed).Select(x => x.GetProperty("usingFallback").GetBoolean()).SequenceEqual(
                new[] { true, true, false, true }));
            Require(root.Reads == reads + 5 && converter.Calls == calls + 3);
            Require(!changed.GetRawText().Contains("Amount", StringComparison.Ordinal));
            var empty = await Watch("read", subscription, 4);
            Require(Changes(empty).Length == 0 && Sequence(empty) == 4);
            for (int i = 0; i < 69; i++) root.Set(new StatusLeaf(100));
            var stopped = await Watch("stop", subscription, 4);
            Require(Status(stopped) == "stopped" && Sequence(stopped) == 73 && stopped.GetProperty("missed").GetInt64() == 5);
            Require(Changes(stopped).Length == 64 && Changes(stopped)[0].GetProperty("sequence").GetInt64() == 10);
            Require(Status(await Watch("read", subscription)) == "StaleSubscription");
            Require(ListenerCount(expression) == listeners);

            root.Set(new object());
            started = await Watch("start");
            subscription = started.GetProperty("subscriptionId").GetString()!;
            Require(started.GetProperty("initial").GetString() == "PathError" && started.GetProperty("initialUsingFallback").GetBoolean());
            root.Set(new StatusLeaf(100));
            Require(Changes(await Watch("read", subscription)).Single().GetProperty("bindingStatus").GetString() == "Active");
            BindingOperations.ClearBinding(button, FrameworkElement.WidthProperty);
            button.SetBinding(FrameworkElement.WidthProperty, declaration);
            Require(Status(await Watch("read", subscription)) == "StaleSubscription");
            Require(ListenerCount(expression) == listeners);
            expression = Expression();
            listeners = ListenerCount(expression);
            subscription = (await Watch("start")).GetProperty("subscriptionId").GetString()!;
            button.DataContext = new object();
            Require(Status(await Watch("read", subscription)) == "StaleSubscription");
            Require(ListenerCount(expression) == listeners);
            key = await Select();
            subscription = (await Watch("start")).GetProperty("subscriptionId").GetString()!;
            key = await Select();
            Require(Status(await Watch("read", subscription)) == "StaleSubscription");
            Require(ListenerCount(expression) == listeners);
            subscription = (await Watch("start")).GetProperty("subscriptionId").GetString()!;
            var unloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            button.Unloaded += (_, _) => unloaded.TrySetResult();
            parent.Children.Remove(button);
            await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(ListenerCount(expression) == listeners);
            parent.Children.Add(button);
            parent.UpdateLayout();
            Require(Status(await Watch("read", subscription)) == "StaleSubscription");
            key = await Select();
            button.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(StatusLeaf.Amount))
                { Source = new StatusLeaf(100), IsAsync = true, FallbackValue = 100d });
            Require(Status(await Watch("start")) == "WatchUnavailable");
            var multi = new MultiBinding { Converter = new MultiConverter() };
            multi.Bindings.Add(new Binding("Branch.Amount") { Source = root });
            button.SetBinding(FrameworkElement.WidthProperty, multi);
            Require(Status(await Watch("start")) == "WatchUnavailable");
            button.SetBinding(FrameworkElement.WidthProperty, declaration);
            Require(Status(await Watch("start", part: Guid.NewGuid().ToString("N"))) == "WatchUnavailable");
            await CheckPrivateValue();
            if (checkExpiry)
            {
                expression = Expression();
                listeners = ListenerCount(expression);
                subscription = (await Watch("start")).GetProperty("subscriptionId").GetString()!;
                Require(ListenerCount(expression) == listeners + 1);
                await Task.Delay(TimeSpan.FromSeconds(61));
                Require(ListenerCount(expression) == listeners);
                Require(Status(await Watch("read", subscription)) == "StaleSubscription");
                Console.WriteLine("WPF 8 binding watch expired and detached without a read.");
            }
            Console.WriteLine("WPF 8 synchronous binding status, fallback, unchanged effective value, cursor and invalidation passed.");

            async Task<string> Select()
            {
                var summary = (await send("summary", null, null)).GetProperty("summary");
                return summary.GetProperty("elements").EnumerateArray()
                    .Single(x => x.GetProperty("name").GetString() == button.Name).GetProperty("elementId").GetString()!;
            }
            async Task<JsonElement> Watch(string action, string? subscriptionId = null, long afterSequence = 0, string? part = null, string propertyName = "Width")
            {
                var reply = await send("watchBinding", key, new
                {
                    propertyName, action, subscriptionId, afterSequence, bindingPartId = part
                });
                // A failed old candidate must identify the first unavailable response.
                if (!reply.TryGetProperty("bindingStatuses", out var page))
                    throw new InvalidOperationException($"Binding status response missing: {reply.GetRawText()}");
                return page;
            }
            async Task CheckPrivateValue()
            {
                var privateValue = new PrivateValue();
                var source = new StatusRoot();
                source.Set(privateValue);
                button.SetBinding(FrameworkElement.TagProperty,
                    new Binding("Branch.Value") { Source = source, FallbackValue = "Private fallback" });
                var initialReads = source.Reads;
                var initialFormats = privateValue.Formats;
                var valueReads = privateValue.Reads;
                var page = await Watch("start", propertyName: "Tag");
                Require(Status(page) == "started" && source.Reads == initialReads &&
                    privateValue.Reads == valueReads && privateValue.Formats == initialFormats);
                string privateSubscription = page.GetProperty("subscriptionId").GetString()!;
                source.Set(new object());
                var end = await Watch("stop", privateSubscription, propertyName: "Tag");
                Require(end.GetProperty("current").GetString() == "PathError" && end.GetProperty("currentUsingFallback").GetBoolean());
                Require(source.Reads == initialReads + 1 && privateValue.Reads == valueReads &&
                    privateValue.Formats == initialFormats);
                Require(!end.GetRawText().Contains("Private fallback", StringComparison.Ordinal) &&
                    !end.GetRawText().Contains("Private object", StringComparison.Ordinal));
                BindingOperations.ClearBinding(button, FrameworkElement.TagProperty);
            }
            BindingExpression Expression() => button.GetBindingExpression(FrameworkElement.WidthProperty)!;
        }
        finally { parent.Children.Remove(button); parent.Children.Remove(other); }
    }

    private static int ListenerCount(BindingExpressionBase expression) =>
        (typeof(BindingExpressionBase).GetField("ValueChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(expression) as Delegate)?.GetInvocationList().Length ?? 0;

    private static string? Status(JsonElement page) => page.GetProperty("status").GetString();
    private static long Sequence(JsonElement page) => page.GetProperty("lastSequence").GetInt64();
    private static JsonElement[] Changes(JsonElement page) => page.GetProperty("changes").EnumerateArray().ToArray();

    private sealed class StatusRoot : INotifyPropertyChanged
    {
        private object? branch = new StatusLeaf(100);
        public int Reads;
        public object? Branch { get { Reads++; return branch; } }
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Set(object? value) { branch = value; PropertyChanged?.Invoke(this, new(nameof(Branch))); }
    }

    private sealed record StatusLeaf(double Amount);
    private sealed class PrivateValue
    {
        public int Reads, Formats;
        public object Value { get { Reads++; return this; } }
        public override string ToString() { Formats++; return "Private object"; }
    }
    private sealed class StatusConverter : IValueConverter
    {
        public int Calls;
        public object Convert(object value, Type type, object parameter, CultureInfo culture)
        {
            Calls++;
            return value switch { 222d => DependencyProperty.UnsetValue, 333d => Binding.DoNothing, _ => value };
        }
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
    private sealed class MultiConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type type, object parameter, CultureInfo culture) => 100d;
        public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
