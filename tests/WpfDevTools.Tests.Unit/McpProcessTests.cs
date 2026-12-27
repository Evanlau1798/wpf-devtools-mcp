using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WpfDevTools.Inspector;
using Xunit;

namespace WpfDevTools.Tests.Unit;

[CollectionDefinition("MCP process", DisableParallelization = true)]
public sealed class McpProcessCollection;

[Collection("MCP process")]
public sealed partial class McpProcessTests
{
    [Fact]
    public async Task DescribesOnlyThePreviewOperationsAndReturnsNoCandidateData()
    {
        Assert.Empty(WindowEndpoint.Discover());
        await using var client = new Client();
        await client.Initialize();
        var listing = await client.Invoke("tools/list", new { });
        Assert.Equal(new[] { "clear_dp_value", "connect", "disconnect", "element_screenshot", "evaluate_commands", "execute_command",
                "find_binding_leaks", "fire_routed_event",
                "force_binding_update", "get_applied_styles", "get_binding",
                "get_bindings", "get_clipping_info", "get_commands",
                "get_dp_metadata",
                "get_dp_value_source", "get_event_handlers", "get_interaction_readiness", "get_layout_info", "get_logical_tree", "get_namescope", "get_processes",
                "get_render_stats", "get_resource_chain", "get_template_tree", "get_triggers", "get_ui_summary", "get_validation_errors", "get_viewmodel",
                "get_visual_count",
                "get_visual_tree", "get_window_title", "highlight_element", "invalidate_layout", "modify_viewmodel",
                "override_style_setter", "ping", "read_binding_number",
                "read_viewmodel_property", "read_winui_field", "scroll_to_element", "select_winui_field", "serialize_to_xaml", "set_dp_value",
                "trace_routed_events", "watch_binding_status", "watch_dp_changes" },
            listing.GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()).OrderBy(value => value, StringComparer.Ordinal));
        var bindingHelp = listing.GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == "get_bindings")
            .GetProperty("description").GetString();
        Assert.Contains(".NET 8", bindingHelp);
        Assert.Contains("wpf-catalog", bindingHelp);
        Assert.Contains(".NET 10", bindingHelp);
        Assert.Contains("Path segments, fallback state and update IDs are unavailable on .NET 8.", bindingHelp);
        var logical = listing.GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == "get_logical_tree");
        string? instructions = logical.GetProperty("description").GetString();
        Assert.Contains("sdkName", instructions);
        Assert.Contains("logicalTree", instructions);
        var resources = listing.GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == "get_resource_chain");
        string? sourceHint = resources.GetProperty("description").GetString();
        Assert.Contains("reportedStaticResources", sourceHint);
        Assert.Contains("reportedResolution", sourceHint);
        Assert.Contains("startup", sourceHint);
        var missing = await client.Tool("connect", new { }, success: false);
        Assert.Equal("NoDebugWindow", missing.GetProperty("code").GetString());
        Assert.DoesNotContain(Environment.ProcessPath!, missing.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [WpfFact]
    public async Task TrustedServerConnectsAndReusesTheSessionWithoutOpeningAnyWindow()
    {
        Assert.Empty(WindowEndpoint.Discover());
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var window = CreateWindow();
        await using var client = new Client();
        var listener = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            await client.Initialize();
            var connection = await client.Tool("connect", new { });
            string? targetId = connection.GetProperty("targetId").GetString();
            Assert.False(string.IsNullOrEmpty(targetId));
            var scene = await client.Tool("get_ui_summary", new { targetId });
            Assert.DoesNotContain("SyntheticSecret", scene.GetRawText());
            var element = Assert.Single(scene.GetProperty("elements").EnumerateArray());
            Assert.Equal("Save", element.GetProperty("name").GetString());
            var elementId = element.GetProperty("elementId").GetString();
            var read = await client.Tool("get_interaction_readiness", new { targetId, elementId });
            Assert.False(read.GetProperty("commandEvaluated").GetBoolean());
            var ancestor = read.GetProperty("path")[2];
            Assert.Equal("Blocker", ancestor.GetProperty("name").GetString());
            Assert.False(ancestor.GetProperty("localValue").GetBoolean());
            await client.Tool("get_ui_summary", new { targetId = Guid.NewGuid() }, success: false);
            Assert.Empty(window.OwnedWindows.Cast<Window>());
            Assert.False(client.HasWindow);
            await client.Tool("disconnect", new { targetId });
            var again = await client.Tool("connect", new { });
            string? next = again.GetProperty("targetId").GetString();
            Assert.NotEqual(targetId, next);
            await client.Tool("get_interaction_readiness", new { targetId = next, elementId }, success: false);
            stop.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
            await client.Tool("get_ui_summary", new { targetId = next }, success: false);
        }
        finally { window.Close(); }
    }

    [WpfFact]
    public async Task AmbiguityReturnsScopedChoicesInsteadOfOpeningAWindow()
    {
        Assert.Empty(WindowEndpoint.Discover());
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Window[] windows = [CreateWindow("First"), CreateWindow("Second")];
        var listeners = new List<Task>();
        await using var client = new Client();
        try
        {
            foreach (var window in windows)
                listeners.Add(WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token));
            await client.Initialize();
            var ambiguous = await client.Tool("connect", new { }, success: false);
            Assert.Equal("AmbiguousTarget", ambiguous.GetProperty("code").GetString());
            Assert.DoesNotContain("DoNotReturnCandidateTitle", ambiguous.GetRawText());
            Assert.DoesNotContain(Environment.ProcessPath!, ambiguous.GetRawText());
            var choices = ambiguous.GetProperty("choices").EnumerateArray().ToArray();
            Assert.Equal(2, choices.Length);
            long handle = new System.Windows.Interop.WindowInteropHelper(windows[1]).Handle.ToInt64();
            var choice = Assert.Single(choices, row => row.GetProperty("windowHandle").GetInt64() == handle);
            var choiceId = choice.GetProperty("choiceId").GetString();
            var scoped = await client.Tool("get_processes", new { windowHandle = handle });
            Assert.Single(scoped.GetProperty("windows").EnumerateArray());
            var miss = await client.Tool("connect", new { choiceId = "not-a-choice" }, success: false);
            Assert.Equal("StaleChoice", miss.GetProperty("code").GetString());
            var connection = await client.Tool("connect", new { choiceId });
            var targetId = connection.GetProperty("targetId").GetString();
            var summary = await client.Tool("get_ui_summary", new { targetId });
            Assert.Equal("Second", Assert.Single(summary.GetProperty("elements").EnumerateArray()).GetProperty("name").GetString());
            await client.Tool("disconnect", new { targetId });
            await client.Tool("connect", new { choiceId }, success: false);
            Assert.False(client.HasWindow);
            Assert.All(windows, window => Assert.Empty(window.OwnedWindows.Cast<Window>()));
        }
        finally
        {
            foreach (var window in windows) window.Close();
            await Task.WhenAll(listeners).WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    [WpfTheory]
    [InlineData("Order.Ttoal", "PathError", null)]
    [InlineData("Order.Total", "Active", "125")]
    public async Task FieldEvidenceComesFromTheLiveBindingWithoutReevaluatingIt(
        string path, string expectedStatus, string? expectedText)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var window = CreateWindow();
        var order = new Order();
        var text = new TextBlock { Name = "Amount", DataContext = new { Order = order } };
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(path));
        window.Content = text;
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        int reads = order.Reads;
        await using var client = new Client();
        var listener = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            await client.Initialize();
            var connection = await client.Tool("connect", new { });
            string? targetId = connection.GetProperty("targetId").GetString();
            var summary = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            var field = Assert.Single(summary.GetProperty("elements").EnumerateArray());
            Assert.Equal("Amount", field.GetProperty("name").GetString());
            string? elementId = field.GetProperty("elementId").GetString();
            var result = await client.Tool("get_binding", new { targetId, elementId });
            Assert.Equal(expectedStatus, result.GetProperty("bindingStatus").GetString());
            Assert.Equal(path, result.GetProperty("bindingPath").GetString());
            Assert.Equal(expectedText, result.GetProperty("visibleText").GetString());
            Assert.Equal(reads, order.Reads);
            Assert.False(result.GetProperty("sourceEvaluated").GetBoolean());
            if (expectedStatus == "PathError")
            {
                Assert.Equal("UnresolvedSource", result.GetProperty("textState").GetString());
                Assert.False(result.GetProperty("sourceReadAvailable").GetBoolean());
                var replay = await client.Tool("get_binding", new { targetId, elementId }, success: false);
                Assert.Equal("StaleElement", replay.GetProperty("code").GetString());
                var denied = await client.Tool("read_binding_number", new { targetId, elementId }, success: false);
                Assert.Equal("StaleElement", denied.GetProperty("code").GetString());
                Assert.Equal(reads, order.Reads);
            }
            text.DataContext = new { Order = new Order() };
            var stale = await client.Tool("get_binding", new { targetId, elementId }, success: false);
            Assert.Equal("StaleElement", stale.GetProperty("code").GetString());
            await client.Tool("disconnect", new { targetId });
        }
        finally
        {
            window.Close();
            await listener.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    [WpfFact]
    public async Task ExplicitSourceReadIsBoundToOneFieldOnOneInstanceAndCannotReplay()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var window = CreateWindow();
        var order = new Order();
        var field = new TextBlock { Name = "Amount", DataContext = new { Order = order } };
        field.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Order.Total"));
        window.Content = field;
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await using var client = new Client();
        var listener = WpfInspectionHost.ListenAsync(window, client.Executable, stop.Token);
        try
        {
            await client.Initialize();
            var connection = await client.Tool("connect", new { });
            var targetId = connection.GetProperty("targetId").GetString();
            var scene = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            var elementId = Assert.Single(scene.GetProperty("elements").EnumerateArray())
                .GetProperty("elementId").GetString();
            var args = new { targetId, elementId };
            int count = order.Reads;
            var evidence = await client.Tool("get_binding", args);
            Assert.True(evidence.TryGetProperty("sourceReadAvailable", out var available) && available.GetBoolean());
            Assert.Equal(count, order.Reads);
            var read = await client.Tool("read_binding_number", args);
            Assert.Equal(125, read.GetProperty("value").GetInt32());
            Assert.Equal(count + 1, order.Reads);
            var again = await client.Tool("read_binding_number", args, success: false);
            Assert.Equal("SourceReadConsumed", again.GetProperty("code").GetString());
            var basic = await client.Tool("get_binding", args);
            Assert.False(basic.GetProperty("sourceReadAvailable").GetBoolean());
            Assert.Equal("125", basic.GetProperty("visibleText").GetString());
            await client.Tool("read_binding_number", args, success: false);
            Assert.Equal(count + 1, order.Reads);
            await client.Tool("disconnect", new { targetId });
        }
        finally
        {
            window.Close();
            await listener.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    private sealed class Order
    {
        public int Reads { get; private set; }
        [InspectableNumber]
        public int Total { get { Reads++; return 125; } }
    }

    [Theory]
    [InlineData(null, ".NET 10 WPF")]
    [InlineData("{\"runtimeOptions\":SensitiveMarker", ".NET 10 WPF")]
    [InlineData("""{"runtimeOptions":{"tfm":"net8.0","frameworks":[{"name":"Microsoft.WindowsDesktop.App"}]}}""", "8.0.34")]
    [InlineData("""{"runtimeOptions":{"tfm":"net8.0","includedFrameworks":[{"name":"Microsoft.WindowsDesktop.App","version":"8.0.34"},{"name":"Microsoft.NETCore.App","version":"8.0.34"}]}}""", "8.0.34")]
    public async Task DebugLaunchExplainsUnusableRuntimeConfiguration(string? configuration, string requirement)
    {
        await using var client = new Client();
        var temp = Directory.CreateTempSubdirectory("WpfLaunch-");
        var app = Path.Join(temp.FullName, "LegacySample.exe");
        var settings = Path.ChangeExtension(app, ".runtimeconfig.json");
        try
        {
            File.WriteAllBytes(app, []); // Inert path. A process-start error is not a configuration check.
            if (configuration != null) File.WriteAllText(settings, configuration);
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-File");
            start.ArgumentList.Add(Path.Combine(Path.GetDirectoryName(client.Executable)!, "Start-WpfDebugApp.ps1"));
            start.ArgumentList.Add(app);
            using var script = Process.Start(start)!;
            var errors = script.StandardError.ReadToEndAsync();
            var output = script.StandardOutput.ReadToEndAsync();
            await script.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
            Assert.NotEqual(0, script.ExitCode);
            Assert.Empty(await output);
            string explanation = await errors;
            Assert.Contains(requirement, explanation);
            Assert.Contains(".runtimeconfig.json", explanation);
            Assert.DoesNotContain("SensitiveMarker", explanation);
            Assert.DoesNotContain(temp.Name, explanation);
        }
        finally
        {
            File.Delete(settings);
            File.Delete(app);
            temp.Delete();
        }
    }

    [Fact]
    public async Task DebugLaunchPreservesTheUnmodifiedAppAndExposesOnlyItsMainWindow()
    {
        Assert.Empty(WindowEndpoint.Discover());
        await using var client = new Client();
        await client.Initialize();
        var testDir = new DirectoryInfo(AppContext.BaseDirectory);
        var appProject = testDir.Parent!.Parent!.Parent!.Parent!;
        var appPath = Path.Combine(appProject.FullName, "WpfDevTools.Tests.TestApp", "bin",
            testDir.Parent.Name, testDir.Name, "WpfDevTools.Tests.TestApp.exe");
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(appPath)!, "WpfDevTools.Inspector.dll")));
        var launch = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        launch.ArgumentList.Add("-NoProfile");
        launch.ArgumentList.Add("-File");
        launch.ArgumentList.Add(Path.Combine(Path.GetDirectoryName(client.Executable)!, "Start-WpfDebugApp.ps1"));
        launch.ArgumentList.Add(appPath);
        using var script = Process.Start(launch)!;
        await script.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
        Assert.Equal(0, script.ExitCode);
        int pid = int.Parse((await script.StandardOutput.ReadLineAsync())!);
        using var app = Process.GetProcessById(pid);
        Assert.Equal(appPath, app.MainModule!.FileName, ignoreCase: true);
        try
        {
            // A host can connect as soon as the launcher writes the PID.
            var endpoint = Assert.Single(WindowEndpoint.Discover());
            Assert.Equal(pid, endpoint.Owner.Id);
            for (int i = 0; i < 50 && app.MainWindowHandle == 0; i++)
            {
                await Task.Delay(50);
                app.Refresh();
            }
            Assert.Equal(app.MainWindowHandle.ToInt64(), endpoint.Handle);
            var open = await client.Tool("connect", new { });
            Assert.Equal("wpf-launch", open.GetProperty("mode").GetString());
            string? targetId = open.GetProperty("targetId").GetString();
            var summary = await client.Tool("get_ui_summary", new { targetId });
            var button = Assert.Single(summary.GetProperty("elements").EnumerateArray());
            Assert.Equal("CommitOrder", button.GetProperty("name").GetString());
            var elementId = button.GetProperty("elementId").GetString();
            var result = await client.Tool("get_interaction_readiness", new { targetId, elementId });
            Assert.Equal("Editor", result.GetProperty("path")[1].GetProperty("name").GetString());
            var fields = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            foreach (var (name, status) in new[] { ("Amount", "Active"), ("Missing", "PathError") })
            {
                var field = Assert.Single(fields.GetProperty("elements").EnumerateArray(),
                    e => e.GetProperty("name").GetString() == name);
                elementId = field.GetProperty("elementId").GetString();
                var binding = await client.Tool("get_binding", new { targetId, elementId });
                Assert.Equal(status, binding.GetProperty("bindingStatus").GetString());
            }
            Assert.True(app.CloseMainWindow());
            await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(0, app.ExitCode);
            await client.Tool("get_ui_summary", new { targetId }, success: false);
        }
        finally
        {
            if (!app.HasExited) app.Kill();
        }
    }

    private static Window CreateWindow(string name = "Save")
    {
        var save = new Button { Name = name, Content = "SyntheticSecret" };
        var inner = new Grid { Name = "Inner", Children = { save } };
        var window = new Window
        {
            Title = "DoNotReturnCandidateTitle",
            ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000,
            Width = 240, Height = 160, Content = new Grid { Name = "Blocker", IsEnabled = false, Children = { inner } }
        };
        window.Show();
        return window;
    }

    private sealed class Client : IAsyncDisposable
    {
        private readonly Process process;
        private readonly Task<string> errors;
        private readonly CancellationTokenSource limit;
        private int id;

        public Client(int timeoutSeconds = 30)
        {
            limit = new(TimeSpan.FromSeconds(timeoutSeconds));
            const string name = "WpfDevTools.Mcp.Server";
            var testDir = new DirectoryInfo(AppContext.BaseDirectory);
            var root = testDir.Parent!.Parent!.Parent!.Parent!.Parent!;
            string exe = Path.Combine(root.FullName, "src", name, "bin", testDir.Parent.Name,
                testDir.Name, name + ".exe");
            var options = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8
            };
            process = Process.Start(options)!;
            errors = process.StandardError.ReadToEndAsync();
        }

        public bool HasWindow
        {
            get { process.Refresh(); return process.MainWindowHandle != 0; }
        }

        public int HostId => process.Id;
        public string Executable => process.StartInfo.FileName;

        public async Task Initialize()
        {
            var hello = await Invoke("initialize", new
            {
                protocolVersion = "2025-11-25",
                capabilities = new { },
                clientInfo = new { name = "local-test", version = "1.0" }
            });
            Assert.True(hello.TryGetProperty("serverInfo", out _));
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        }

        public async Task<JsonElement> Tool(string name, object arguments, bool success = true)
        {
            var result = await Invoke("tools/call", new { name, arguments });
            Assert.Equal(!success, result.GetProperty("isError").GetBoolean());
            var structured = result.GetProperty("structuredContent");
            Assert.Equal(success, structured.GetProperty("success").GetBoolean());
            return structured;
        }

        public async Task<JsonElement[]> Duplicate(string name, object arguments)
        {
            var pending = new HashSet<int> { ++id, ++id };
            foreach (var key in pending)
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
                    { jsonrpc = "2.0", id = key, method = "tools/call", @params = new { name, arguments } }));
            var replies = new List<JsonElement>();
            while (pending.Count > 0 && await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (!root.TryGetProperty("id", out var key)) continue;
                Assert.True(pending.Remove(key.GetInt32()));
                replies.Add(root.GetProperty("result").GetProperty("structuredContent").Clone());
            }
            Assert.Empty(pending);
            return replies.ToArray();
        }

        public Action<string, JsonElement>? Notification { get; set; }

        public async Task<JsonElement> Invoke(string method, object parameters)
        {
            var message = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++id, method, @params = parameters });
            await process.StandardInput.WriteLineAsync(message);
            while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (!root.TryGetProperty("id", out var value))
                {
                    if (Notification != null && root.TryGetProperty("method", out var verb))
                        Notification(verb.GetString()!, root.GetProperty("params").Clone());
                    continue;
                }
                Assert.Equal(id, value.GetInt32());
                Assert.True(root.TryGetProperty("result", out var result), line);
                return result.Clone();
            }
            throw new IOException("Server ended before returning a result.");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                process.StandardInput.Close();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.DoesNotContain("SyntheticSecret", await errors);
                Assert.Equal(0, process.ExitCode);
            }
            finally
            {
                if (!process.HasExited) process.Kill();
                process.Dispose();
                limit.Dispose();
            }
        }
    }
}
