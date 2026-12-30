using System.IO;
using System.IO.Pipes;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Animation;
using WpfDevTools.Inspector;

internal static partial class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application();
        var model = new Model();
        var button = new Button { Name = "Submit", Command = model };
        button.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Model.Label)));
        var window = new Window
        {
            DataContext = model, Content = new Grid { IsEnabled = false, Children = { button } },
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000, Width = 180, Height = 90
        };
        int result = 1;
        window.ContentRendered += Check;
        app.Run(window);
        return result;

        async void Check(object? sender, EventArgs args)
        {
            window.ContentRendered -= Check;
            try
            {
                var json = typeof(JsonSerializer).Assembly;
                Require(json.GetName().Version?.Major == 8);
                var prior = JsonSerializer.Serialize(new { sample = 17 });
                (bool Launch, bool? Reuse, bool Expiry)[] profiles =
                    [(false, null, true), (false, null, false), (true, null, false), (false, false, false), (false, true, false)];
                foreach (var profile in profiles)
                {
                    var reference = await Exercise(window, model, profile.Expiry, profile.Launch, profile.Reuse);
                    for (int attempt = 0; attempt < 12 && reference.IsAlive; attempt++)
                    {
                        await Task.Delay(100);
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    }
                    Require(!reference.IsAlive && prior == JsonSerializer.Serialize(new { sample = 17 }));
                    Require(AssemblyLoadContext.Default.Assemblies.Single(a => a.GetName().Name == "System.Text.Json") == json);
                    Require(!AssemblyLoadContext.Default.Assemblies.Any(a => a.GetName().Name == "WpfDevTools.Inspector"));
                }
                Console.WriteLine("WPF 8 isolation, restricted requests and collection passed.");
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { window.Close(); }
        }
    }

    // Raise events only from this disposable app. The inspector can't request dispatch.
    private static async Task CheckRoutes(Grid parent, string key,
        Func<string, string?, object?, object?, object?, Task<JsonElement>> send)
    {
        var button = (Button)parent.Children[0];
        int calls = 0;
        RoutedEventHandler handled = (_, args) => { calls++; args.Handled = true; };
        async Task<JsonElement> Inventory(string element, RoutedEvent signal)
        {
            var body = new { eventName = signal.Name, ownerType = signal.OwnerType.FullName, dispatchId = (string?)null };
            var report = (await send("eventHandlers", element, null, body, null)).GetProperty("events");
            Require(!report.TryGetProperty("dispatchId", out var grant) || grant.ValueKind == JsonValueKind.Null);
            return report;
        }

        foreach (var strategy in new[] { RoutingStrategy.Tunnel, RoutingStrategy.Direct })
        {
            var signal = EventManager.RegisterRoutedEvent("Probe" + Guid.NewGuid().ToString("N"), strategy,
                typeof(RoutedEventHandler), typeof(Button));
            async Task<JsonElement> Trace(string action, string? subscriptionId)
            {
                var body = new { eventName = signal.Name, ownerType = signal.OwnerType.FullName, action, subscriptionId, afterSequence = 0 };
                return (await send("traceRoute", key, null, null, body)).GetProperty("route");
            }

            UIElement target = strategy == RoutingStrategy.Tunnel ? parent : button;
            target.AddHandler(signal, handled);
            try
            {
                var started = await Trace("start", null);
                int count = strategy == RoutingStrategy.Tunnel ? 1 : 65;
                for (int i = 0; i < count; i++) button.RaiseEvent(new RoutedEventArgs(signal, button));
                var ended = await Trace("stop", started.GetProperty("subscriptionId").GetString());
                var visits = ended.GetProperty("visits").EnumerateArray().ToArray();
                var distances = visits.Select(v => v.GetProperty("distance").GetInt32()).ToArray();
                Require(calls == count && ended.GetProperty("strategy").GetString() == strategy.ToString());
                if (strategy == RoutingStrategy.Tunnel)
                {
                    Require(distances.Length >= 3 && distances[^2] == 1 && distances[^1] == 0);
                    Require(distances.SequenceEqual(distances.Distinct().OrderDescending()));
                    Require(visits.TakeLast(2).All(v => v.GetProperty("handled").GetBoolean()));
                }
                else
                {
                    Require(distances.Length == 64 && distances.All(d => d == 0) && ended.GetProperty("missed").GetInt32() == 1);
                    Require(visits[0].GetProperty("sequence").GetInt32() == 2);
                }
            }
            finally { target.RemoveHandler(signal, handled); }
            calls = 0;
            Require((await Inventory(key, signal)).GetProperty("handlers").GetArrayLength() == 0);
        }

        var local = EventManager.RegisterRoutedEvent("Local" + Guid.NewGuid().ToString("N"), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(Button));
        for (int i = 0; i < 49; i++) button.AddHandler(local, handled, true);
        try
        {
            var over = await Inventory(key, local);
            Require(over.GetProperty("status").GetString() == "HandlerLimit");
            button.RemoveHandler(local, handled);
            var exact = await Inventory(key, local);
            Require(exact.GetProperty("handlers").GetArrayLength() == 48 && calls == 0);
        }
        finally { for (int i = 0; i < 48; i++) button.RemoveHandler(local, handled); }

        var factory = new FrameworkElementFactory(typeof(Button), "TemplateButton");
        factory.AddHandler(local, handled, true);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
        var trigger = new EventTrigger(local);
        var storyboard = new Storyboard();
        var opacity = new DoubleAnimation(0.5, TimeSpan.Zero);
        Storyboard.SetTargetProperty(opacity, new PropertyPath(UIElement.OpacityProperty));
        storyboard.Children.Add(opacity);
        trigger.Actions.Add(new BeginStoryboard { Storyboard = storyboard });
        template.Triggers.Add(trigger);
        var host = new Button { Name = "TemplateHost", Template = template };
        parent.Children.Add(host);
        try
        {
            parent.UpdateLayout();
            var real = (Button)host.Template.FindName("TemplateButton", host);
            // The summary selects a local name. A template namescope entry alone isn't one.
            real.Name = "LocalTemplateButton";
            var items = (await send("summary", null, null, null, null)).GetProperty("summary").GetProperty("elements");
            var owner = items.EnumerateArray().Single(n => n.GetProperty("name").GetString() == "TemplateHost");
            var inventory = await Inventory(owner.GetProperty("elementId").GetString()!, local);
            var self = inventory.GetProperty("handlers").EnumerateArray().Single();
            Require(self.GetProperty("source").GetString() == "template" && host.Opacity == 1);
            host.RaiseEvent(new RoutedEventArgs(local, host));
            await host.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(host.Opacity == 0.5);
            var child = items.EnumerateArray().Single(n => n.GetProperty("name").GetString() == "LocalTemplateButton");
            var metadata = await Inventory(child.GetProperty("elementId").GetString()!, local);
            var entry = metadata.GetProperty("handlers").EnumerateArray().Single();
            Require(entry.GetProperty("source").GetString() == "parentTemplate" && calls == 0);
            real.RaiseEvent(new RoutedEventArgs(local, real));
            Require(calls == 1);

            var childKey = child.GetProperty("elementId").GetString()!;
            async Task<JsonElement> Follow(string action, string? subscriptionId)
            {
                var body = new { eventName = local.Name, ownerType = local.OwnerType.FullName, action, subscriptionId, afterSequence = 0 };
                return (await send("traceRoute", childKey, null, null, body)).GetProperty("route");
            }
            var started = await Follow("start", null);
            string subscription = started.GetProperty("subscriptionId").GetString()!;
            var unloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            real.Unloaded += (_, _) => unloaded.TrySetResult();
            parent.Children.Remove(host);
            await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(2));
            parent.Children.Add(host);
            parent.UpdateLayout();
            var stale = await Follow("read", subscription);
            Require(stale.GetProperty("status").GetString() == "StaleSubscription" && calls == 1);
        }
        finally { parent.Children.Remove(host); }
    }

    private static async Task<WeakReference> Exercise(Window window, Model model, bool checkExpiry, bool launch, bool? reuse)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var path = Path.Join(AppContext.BaseDirectory, "WpfDevTools.Mcp.Server.exe");
        var listener = WpfInspectionHost.ListenAsync(window, path, stop.Token);
        try
        {
            if (listener.IsCompleted) await listener;
            var context = AssemblyLoadContext.All.Single(c => c.IsCollectible &&
                c.Assemblies.Any(a => a.GetName().Name == "WpfDevTools.Inspector"));
            var inspector = context.Assemblies.Single(a => a.GetName().Name == "WpfDevTools.Inspector");
            // Exercise the embedded session directly so the MCP server cannot mask a missing inspector guard.
            var method = inspector.GetType("WpfDevTools.Inspector.InspectionSession", true)!
                .GetMethod("ServeAsync", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            string name = "Wpf8Test." + Guid.NewGuid().ToString("N");
            var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
            using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, options);
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, options);
            await Task.WhenAll(pipe.WaitForConnectionAsync(stop.Token), client.ConnectAsync(stop.Token));
            var serving = (Task)method.Invoke(null, [pipe, window, (Func<bool>)(() => true), stop.Token, launch, reuse])!;
            int id = 0;
            Guid targetId = Guid.Empty;
            var hello = await Send("connect");
            targetId = hello.GetProperty("targetId").GetGuid();
            string expectedMode = reuse.HasValue ? "wpf-attach-net8" : launch ? "wpf-launch-net8" : "wpf-sdk-net8";
            Require(targetId != Guid.Empty && hello.GetProperty("mode").GetString() == expectedMode);
            Require(reuse.HasValue ? hello.GetProperty("reusedExistingHost").GetBoolean() == reuse :
                hello.GetProperty("reusedExistingHost").ValueKind == JsonValueKind.Null);
            Require(!hello.TryGetProperty("bindingStatusWatches", out _) && !hello.TryGetProperty("bindingPartWatches", out _));
            Require(hello.TryGetProperty("synchronousBindingStatusWatches", out var synchronous) && synchronous.GetBoolean());
            Require(context.Assemblies.Single(a => a.GetName().Name == "System.Text.Json").GetName().Version?.Major == 10);
            var counts = (model.Reads, model.Evaluations);
            var item = (await Send("summary")).GetProperty("summary").GetProperty("elements").EnumerateArray().Single();
            string key = item.GetProperty("elementId").GetString()!;
            Require(item.GetProperty("name").GetString() == "Submit");
            var selected = await Send("bindings", key, new { propertyName = "Content", recursive = false });
            Require(!selected.TryGetProperty("error", out var failure) || failure.ValueKind == JsonValueKind.Null);
            Require(hello.GetProperty("catalogBindings").GetBoolean());
            var scan = selected.GetProperty("property").GetProperty("scan");
            Require(scan.GetProperty("coverage").GetString() == "wpf-catalog" && !scan.TryGetProperty("update", out _));
            var part = scan.GetProperty("bindings").EnumerateArray().Single()
                .GetProperty("parts").EnumerateArray().Single();
            Require(part.GetProperty("path").GetString() == "Label" && part.GetProperty("status").GetString() == "Active");
            Require(!selected.GetRawText().Contains("Apply", StringComparison.Ordinal));
            var tree = await Send("bindings", property: new { propertyName = (string?)null, recursive = true });
            var report = tree.GetProperty("property").GetProperty("scan");
            Require(report.GetProperty("visited").GetInt32() > 1 &&
                report.GetProperty("bindings").EnumerateArray().Any(row => row.GetProperty("name").GetString() == "Submit"));
            var custom = await Send("bindings", key, new { propertyName = "NotRegistered" });
            Require(custom.GetProperty("property").GetProperty("error").GetString() == "UnsupportedProperty");
            var source = (await Send("source", key, new { propertyName = "Content" }))
                .GetProperty("property").GetProperty("source");
            Require(source.GetProperty("isExpression").GetBoolean() && source.GetProperty("valueState").GetString() == "Withheld");
            Require(!source.TryGetProperty("changeId", out _) && !source.TryGetProperty("styleAction", out _));
            Require((await Send("invalidateLayout")).GetProperty("error").GetString() == "Unsupported");
            var pathValues = (await Send("inspect", key)).GetProperty("observation").GetProperty("path");
            Require(!pathValues[0].GetProperty("effective").GetBoolean() && !pathValues[1].GetProperty("localValue").GetBoolean());
            var denied = await Send("raiseEvent", key, routed: new
            {
                eventName = "Click", ownerType = (string?)null, dispatchId = Guid.NewGuid().ToString("N")
            });
            Require(denied.GetProperty("error").GetString() == "Unsupported");
            var handlers = (await Send("eventHandlers", key,
                routed: new { eventName = "Click", ownerType = (string?)null, dispatchId = (string?)null })).GetProperty("events");
            Require(handlers.GetProperty("status").GetString() == "Observed" &&
                handlers.GetProperty("dispatchId").ValueKind == JsonValueKind.Null);
            await CheckRoutes((Grid)window.Content, key, (method, element, property, routed, trace) => Send(method, element, property, routed, trace));
            await CheckBindingStatuses((Grid)window.Content, (method, element, watch) => Send(method, element, watch: watch), checkExpiry);
            var fields = (await Send("fields")).GetProperty("summary");
            Require(fields.GetProperty("elements").GetArrayLength() == 0);
            var again = (await Send("summary")).GetProperty("summary").GetProperty("elements").EnumerateArray().Single();
            string next = again.GetProperty("elementId").GetString()!;
            var expression = ((Button)((Grid)window.Content).Children[0]).GetBindingExpression(ContentControl.ContentProperty)!;
            int priorListeners = ListenerCount(expression);
            var bindingWatch = await Send("watchBinding", next, watch: new
            {
                propertyName = "Content", action = "start", subscriptionId = (string?)null, afterSequence = 0
            });
            Require(bindingWatch.GetProperty("bindingStatuses").GetProperty("status").GetString() == "started" &&
                ListenerCount(expression) == priorListeners + 1);
            var trace = await Send("traceRoute", next, trace: new
            {
                eventName = "Click", ownerType = (string?)null, action = "start",
                subscriptionId = (string?)null, afterSequence = 0
            });
            Require(trace.GetProperty("route").GetProperty("status").GetString() == "started");
            // Leave the route and binding watches active. Disconnect must release both and the context.
            Require(counts == (model.Reads, model.Evaluations));
            client.Close();
            await serving.WaitAsync(stop.Token);
            for (int attempt = 0; attempt < 100 && ListenerCount(expression) != priorListeners; attempt++) await Task.Delay(10);
            Require(ListenerCount(expression) == priorListeners);
            Console.WriteLine($"In-process session {expectedMode}, reuse={reuse} passed and disconnected.");
            return new WeakReference(context);

            async Task<JsonElement> Send(string method, string? elementId = null, object? property = null,
                object? routed = null, object? trace = null, object? watch = null)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(new { id = ++id, method, targetId, elementId, property, routed, trace, watch });
                await client.WriteAsync(BitConverter.GetBytes(body.Length), stop.Token);
                await client.WriteAsync(body, stop.Token);
                byte[] header = new byte[4];
                await client.ReadExactlyAsync(header, stop.Token);
                int size = BitConverter.ToInt32(header);
                Require(size is > 0 and <= 131072);
                byte[] bytes = new byte[size];
                await client.ReadExactlyAsync(bytes, stop.Token);
                var reply = JsonSerializer.Deserialize<JsonElement>(bytes);
                Require(reply.GetProperty("id").GetInt32() == id &&
                    (id == 1 || reply.GetProperty("targetId").GetGuid() == targetId));
                return reply;
            }
        }
        finally
        {
            stop.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static void Require(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!condition) throw new InvalidOperationException($"WPF 8 isolation check failed at line {line}.");
    }

    private sealed class Model : ICommand
    {
        internal int Reads;
        internal int Evaluations;
        public string Label { get { Reads++; return "Apply"; } }
        public bool CanExecute(object? parameter) { Evaluations++; return true; }
        public void Execute(object? parameter) => throw new InvalidOperationException();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }
}
