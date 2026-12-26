using System.IO;
using System.IO.Pipes;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WpfDevTools.Inspector;

internal static class Program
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
                for (int i = 0; i < 2; i++)
                {
                    var reference = await Exercise(window, model);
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

    private static async Task<WeakReference> Exercise(Window window, Model model)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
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
            var serving = (Task)method.Invoke(null, [pipe, window, (Func<bool>)(() => true), stop.Token, false, null])!;
            int id = 0;
            Guid targetId = Guid.Empty;
            var hello = await Send("connect");
            targetId = hello.GetProperty("targetId").GetGuid();
            Require(targetId != Guid.Empty && hello.GetProperty("mode").GetString() == "wpf-sdk-net8");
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
            Require((await Send("source", key, new { propertyName = "Content" })).GetProperty("error").GetString() == "Unsupported");
            Require((await Send("fields")).GetProperty("error").GetString() == "Unsupported");
            Require((await Send("invalidateLayout")).GetProperty("error").GetString() == "Unsupported");
            var pathValues = (await Send("inspect", key)).GetProperty("observation").GetProperty("path");
            Require(!pathValues[0].GetProperty("effective").GetBoolean() && !pathValues[1].GetProperty("localValue").GetBoolean());
            Require(counts == (model.Reads, model.Evaluations));
            client.Close();
            await serving.WaitAsync(stop.Token);
            return new WeakReference(context);

            async Task<JsonElement> Send(string method, string? elementId = null, object? property = null)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(new { id = ++id, method, targetId, elementId, property });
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
