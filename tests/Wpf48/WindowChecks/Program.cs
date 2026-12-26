using System.Diagnostics;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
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
        var window = new Window { Content = panel, ShowActivated = false, ShowInTaskbar = false };
        window.ContentRendered += Run;
        return app.Run(window);

        async void Run(object? sender, EventArgs e)
        {
            window.ContentRendered -= Run;
            try
            {
                await Check(args[0], window, panel);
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

    private static async Task Check(string executable, Window window, StackPanel panel)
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
            var session = await Tool("connect", scope);
            if ((string)session["mode"] != "wpf-sdk-net48") throw new InvalidDataException();
            var target = new { targetId = (string)session["targetId"] };
            var ping = await Tool("ping", target);
            if ((string)ping["probe"] != "wpf-dispatcher" || Convert.ToInt64(ping["windowHandle"]) != scope.windowHandle)
                throw new InvalidDataException();
            int before = (int)(await Tool("get_visual_count", target))["total"];
            panel.Children.Add(new Border { Child = new Border(), Visibility = Visibility.Collapsed });
            int after = (int)(await Tool("get_visual_count", target))["total"];
            if (before < 2 || after != before + 2) throw new InvalidDataException();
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

    private static async Task Bounded(Task work)
    {
        if (await Task.WhenAny(work, Task.Delay(6500)) != work) throw new TimeoutException();
        await work;
    }
}
