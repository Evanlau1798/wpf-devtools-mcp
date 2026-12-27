using System.Diagnostics;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Media3D;
using WpfDevTools.Inspector;
using ObjectMap = System.Collections.Generic.Dictionary<string, object>;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1 || !File.Exists(args[0])) return 2;
        var app = new Application();
        var panel = new StackPanel();
        var save = new Button { Name = "Save", DataContext = new Row(1) };
        var group = new StackPanel { Name = "Gate", IsEnabled = false, Children = { save } };
        panel.Children.Add(group);
        panel.Children.Add(new Button { Name = "Save" });
        var window = new Window { Content = panel, ShowActivated = false, ShowInTaskbar = false };
        window.ContentRendered += Run;
        return app.Run(window);

        async void Run(object? sender, EventArgs e)
        {
            window.ContentRendered -= Run;
            try
            {
                await Check(args[0], window, panel, group, save);
                Console.WriteLine("CLR4 window checks passed.");
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                app.Shutdown(1);
            }
        }
    }

    private sealed class CustomPanel : StackPanel
    {
        public int Reads;
        protected override int VisualChildrenCount
        {
            get { Reads++; return base.VisualChildrenCount; }
        }
    }

    private sealed class Count3D : UIElement3D
    {
        public int Reads;
        protected override int Visual3DChildrenCount
        {
            get { Reads++; return base.Visual3DChildrenCount; }
        }
    }

    private sealed class Child3D : UIElement3D
    {
        public int Reads;
        private readonly ModelVisual3D child = new();
        public Child3D() => AddVisual3DChild(child);
        protected override int Visual3DChildrenCount => 1;
        protected override Visual3D GetVisual3DChild(int index)
        {
            Reads++;
            return index == 0 ? child : throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private sealed class Row(int key)
    {
        private int Key => key;
        public override bool Equals(object? obj) => obj is Row other && other.Key == key;
        public override int GetHashCode() => key;
    }

    private static async Task Check(string executable, Window window, StackPanel panel, StackPanel group, Button save)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var listener = WpfInspectionHost.ListenAsync(window, executable, stop.Token);
        if (listener.IsCompleted) await listener;
        using var server = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        });
        var json = new JavaScriptSerializer();
        int sequence = 0;
        try
        {
            await Request("initialize", new
            {
                protocolVersion = "2025-11-25", capabilities = new { },
                clientInfo = new { name = "window-checks", version = "1" }
            });
            await server.StandardInput.WriteLineAsync(
                json.Serialize(new { jsonrpc = "2.0", method = "notifications/initialized" }));
            using var process = Process.GetCurrentProcess();
            var scope = new { processId = process.Id, windowHandle = new WindowInteropHelper(window).Handle.ToInt64() };
            var expected = Environment.Is64BitProcess ? "X64" : "X86";
            Console.WriteLine($"Checking CLR4 {expected} with {executable}.");
            if ((await Tool("get_processes", scope))["windows"] is not System.Collections.IList { Count: 1 } matches ||
                matches[0] is not ObjectMap entry || (string)entry["architecture"] != expected)
                throw new InvalidDataException("Wrong architecture in process listing.");
            var session = await Tool("connect", scope);
            if (session["success"] is not true) throw new InvalidDataException(json.Serialize(session));
            if ((string)session["mode"] != "wpf-sdk-net48") throw new InvalidDataException();
            var target = new { targetId = (string)session["targetId"] };
            var ping = await Tool("ping", target);
            if ((string)ping["architecture"] != expected || (string)ping["probe"] != "wpf-dispatcher" ||
                Convert.ToInt64(ping["windowHandle"]) != scope.windowHandle)
                throw new InvalidDataException();
            int before = (int)(await Tool("get_visual_count", target))["total"];
            panel.Children.Add(new Border { Child = new Border(), Visibility = Visibility.Collapsed });
            int after = (int)(await Tool("get_visual_count", target))["total"];
            if (before < 2 || after != before + 2) throw new InvalidDataException();
            var count3D = new Count3D();
            var child3D = new Child3D();
            var viewport = new Viewport3D { Height = 12, Children = { count3D, child3D } };
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            viewport.Loaded += (_, _) => ready.TrySetResult(true);
            panel.Children.Add(viewport);
            await Bounded(ready.Task);
            int counts = count3D.Reads, children = child3D.Reads;
            var projected = new WindowInspection(window).Summarize();
            if (!viewport.IsVisible || count3D.Reads != counts || child3D.Reads != children ||
                !projected.Truncated || projected.Elements.Count != 2)
                throw new InvalidDataException($"3D reads {count3D.Reads - counts}/{child3D.Reads - children}, truncated {projected.Truncated}.");
            var model = await Tool("get_ui_summary", target);
            if (model["truncated"] is not true) throw new InvalidDataException();
            panel.Children.Remove(viewport);
            var custom = new CustomPanel { Children = { new Button { Name = "SkipMe" } } };
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            custom.Loaded += (_, _) => loaded.TrySetResult(true);
            panel.Children.Add(custom);
            await Bounded(loaded.Task);
            int reads = custom.Reads;
            var direct = new WindowInspection(window).Summarize();
            if (!custom.IsLoaded || custom.Reads != reads || !direct.Truncated || direct.Elements.Count != 2)
                throw new InvalidDataException($"Custom read delta {custom.Reads - reads}, loaded {custom.IsLoaded}, truncated {direct.Truncated}, buttons {direct.Elements.Count}.");
            var scene = await Tool("get_ui_summary", target);
            if (scene["success"] is not true) throw new InvalidDataException("Missing CLR4 button summary.");
            if (scene["elements"] is not System.Collections.IList { Count: 2 } buttons || scene["truncated"] is not true)
                throw new InvalidDataException();
            var first = (ObjectMap)buttons[0]!;
            var second = (ObjectMap)buttons[1]!;
            if ((string)first["name"] != "Save" || (string)second["name"] != "Save" ||
                Equals(first["location"], second["location"])) throw new InvalidDataException();
            var selected = new { target.targetId, elementId = (string)first["elementId"] };
            var count = await Tool("get_visual_count", selected);
            if (!count.TryGetValue("total", out var size) || (int)size != Realized(save) ||
                (string)count["rootKind"] != "element" || count["rootIncluded"] is not true)
                throw new InvalidDataException("Expected the selected button subtree. " + json.Serialize(count));
            var content = new StackPanel();
            save.Content = content;
            window.UpdateLayout();
            int baseline = Realized(save);
            content.Children.Add(new Border { Child = new Border(), Visibility = Visibility.Collapsed });
            if ((int)(await Tool("get_visual_count", selected))["total"] != baseline + 2)
                throw new InvalidDataException("Missing collapsed visuals.");
            var hidden = new CustomPanel { Children = { new Border() } };
            content.Children.Add(hidden);
            window.UpdateLayout();
            var incomplete = await Tool("get_visual_count", selected);
            if (!incomplete.TryGetValue("code", out var unavailable) || (string)unavailable != "TreeUnavailable" ||
                incomplete.ContainsKey("total")) throw new InvalidDataException("Unexpected custom child walk.");
            content.Children.Remove(hidden);
            if ((int)(await Tool("get_visual_count", selected))["total"] != baseline + 2)
                throw new InvalidDataException("Selected subtree did not recover.");
            var disabled = await Tool("get_interaction_readiness", selected);
            if (disabled["path"] is not System.Collections.IList { Count: 3 } path ||
                ((ObjectMap)path[0]!)["effective"] is not false ||
                ((ObjectMap)path[1]!)["localValue"] is not false ||
                (string)((ObjectMap)path[1]!)["name"] != "Gate" || disabled["commandEvaluated"] is not false)
                throw new InvalidDataException();
            group.IsEnabled = true;
            var enabled = await Tool("get_interaction_readiness", selected);
            if (enabled["path"] is not System.Collections.IList { Count: 1 } updated ||
                ((ObjectMap)updated[0]!)["effective"] is not true) throw new InvalidDataException();
            await BindingChecks.Verify(save, target.targetId, selected.elementId, Tool);
            save.DataContext = new Row(1);
            var expired = await Tool("get_bindings", new { selected.targetId, selected.elementId, propertyName = "IsEnabled" });
            if (!expired.TryGetValue("code", out var refusal) || (string)refusal != "StaleElement")
                throw new InvalidDataException("A binding query survived a record change.");
            var staleCount = await Tool("get_visual_count", selected);
            if ((string)staleCount["code"] != "StaleElement" || staleCount.ContainsKey("total"))
                throw new InvalidDataException("A count survived a record change.");
            var replaced = await Tool("get_interaction_readiness", selected);
            if ((string)replaced["code"] != "StaleElement") throw new InvalidDataException();
            stop.Cancel();
            await Bounded(listener);
            var stale = await Tool("ping", target);
            if ((string)stale["code"] != "StaleTarget") throw new InvalidDataException();
            var listing = await Tool("get_processes", scope);
            if (listing["windows"] is not System.Collections.IList { Count: 0 } || listing["truncated"] is not false)
                throw new InvalidDataException();
        }
        finally
        {
            stop.Cancel();
            server.StandardInput.Close();
            if (!server.WaitForExit(3000)) server.Kill();
            await Bounded(listener);
        }

        async Task<ObjectMap> Tool(string name, object arguments) =>
            (ObjectMap)(await Request("tools/call", new { name, arguments }))["structuredContent"];

        async Task<ObjectMap> Request(string method, object parameters)
        {
            int id = ++sequence;
            await server.StandardInput.WriteLineAsync(json.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters }));
            while (true)
            {
                var read = server.StandardOutput.ReadLineAsync();
                await Bounded(read);
                var message = json.Deserialize<ObjectMap>(await read ?? throw new EndOfStreamException());
                if (message.TryGetValue("id", out var actual) && Equals(id, actual))
                    return (ObjectMap)message["result"];
            }
        }
    }

    private static int Realized(DependencyObject node)
    {
        int total = 1;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            total += Realized(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        return total;
    }

    private static async Task Bounded(Task work)
    {
        if (await Task.WhenAny(work, Task.Delay(6500)) != work) throw new TimeoutException();
        await work;
    }
}
