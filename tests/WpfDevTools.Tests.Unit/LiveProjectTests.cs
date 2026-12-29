using System.Diagnostics;
using System.IO;
using Xunit;

namespace WpfDevTools.Tests.Unit;

public sealed partial class McpProcessTests
{
    [Fact]
    public async Task OrdinaryProjectIsScopedToTheSelectingHostAndSurvivesReconnection()
    {
        await using var client = new Client(timeoutSeconds: 75);
        await client.Initialize();
        var testDir = new DirectoryInfo(AppContext.BaseDirectory);
        var project = Path.Join(testDir.Parent!.Parent!.Parent!.Parent!.FullName, "WpfDevTools.Tests.TestApp");
        string appPath = Path.Join(project, "bin", testDir.Parent.Name, testDir.Name, "WpfDevTools.Tests.TestApp.exe");
        Assert.False(File.Exists(Path.Join(Path.GetDirectoryName(appPath), "WpfDevTools.Inspector.dll")));
        using var app = Process.Start(new ProcessStartInfo(appPath) { UseShellExecute = false })!;
        Process? selection = null;
        try
        {
            await Until(() => { app.Refresh(); return app.MainWindowHandle != 0; });
            long windowHandle = app.MainWindowHandle.ToInt64();
            var scope = new { processId = app.Id, windowHandle };
            var before = await client.Tool("connect", scope, success: false);
            Assert.Equal("TargetNotEnabled", before.GetProperty("code").GetString());
            selection = SelectProject(client, appPath);
            for (int i = 0; i < 120 && !selection.HasExited && !Enabled(app.Id); i++) await Task.Delay(50);
            var connected = await client.Tool("connect", scope);
            Assert.Equal("wpf-attach", connected.GetProperty("mode").GetString());
            Assert.False(connected.GetProperty("reusedExistingHost").GetBoolean());
            Assert.Equal(new[] { "namedButtons", "isEnabled", "boundText", "commands", "visualCount", "visualTree",
                    "bindings", "dpValueSource", "dpMetadata", "validationErrors", "viewModel", "logicalTree",
                    "nameScope", "xaml", "appliedStyles", "templateTree", "triggers", "resourceChain",
                    "layoutInfo", "clippingInfo", "highlightElement", "elementScreenshot", "windowTitle", "modelCommands", "evaluateCommands",
                    "decimalCommandParameter", "executeCommand", "invalidateLayout", "watchDpChanges",
                    "watchBindingStatus", "watchBindingPart", "watchBooleanChanges", "watchVisibilityChanges",
                    "routedEvents", "renderStats",
                    "bindingRetention", "bindingRows", "scrollToElement", "nestedScroll" },
                connected.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()));
            string targetId = connected.GetProperty("targetId").GetString()!;
            var scene = await client.Tool("get_ui_summary", new { targetId });
            var button = Assert.Single(scene.GetProperty("elements").EnumerateArray());
            string elementId = button.GetProperty("elementId").GetString()!;
            var tree = await client.Tool("get_visual_tree", new { targetId, elementId, depth = 0 });
            var root = Assert.Single(tree.GetProperty("nodes").EnumerateArray());
            Assert.Equal("Button", root.GetProperty("type").GetString());
            var counts = await client.Tool("get_visual_count", new { targetId, elementId });
            Assert.True(counts.GetProperty("total").GetInt32() > 1);
            var observed = await client.Tool("get_interaction_readiness", new { targetId, elementId });
            Assert.Equal("Editor", observed.GetProperty("path")[1].GetProperty("name").GetString());
            Assert.False(observed.GetProperty("path")[1].GetProperty("localValue").GetBoolean());
            Assert.False(observed.GetProperty("commandEvaluated").GetBoolean());
            var fields = await client.Tool("get_ui_summary", new { targetId, kind = "boundText" });
            Assert.False(fields.GetProperty("truncated").GetBoolean());
            // A random target or element GUID can itself contain the digits "125".
            Assert.Equal(targetId, fields.GetProperty("targetId").GetString());
            Assert.Equal(new[] { "elements", "success", "targetId", "truncated" },
                fields.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            var entries = fields.GetProperty("elements").EnumerateArray().ToArray();
            Assert.All(entries, entry =>
            {
                Assert.Equal(new[] { "controlType", "elementId", "location", "name" },
                    entry.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
                Assert.True(Guid.TryParseExact(entry.GetProperty("elementId").GetString(), "N", out _));
                foreach (var field in entry.EnumerateObject().Where(p => p.Name != "elementId"))
                    Assert.DoesNotContain("125", field.Value.GetRawText());
            });
            string Id(string name) => Assert.Single(entries,
                e => e.GetProperty("name").GetString() == name).GetProperty("elementId").GetString()!;
            string amountId = Id("Amount");
            var amount = await client.Tool("get_binding", new { targetId, elementId = amountId });
            Assert.Equal("Order.Total", amount.GetProperty("bindingPath").GetString());
            Assert.Equal("Active", amount.GetProperty("bindingStatus").GetString());
            Assert.Equal("125", amount.GetProperty("visibleText").GetString());
            Assert.False(amount.GetProperty("sourceEvaluated").GetBoolean());
            Assert.False(amount.GetProperty("sourceReadAvailable").GetBoolean());
            var number = await client.Tool("read_binding_number", new { targetId, elementId = amountId }, success: false);
            Assert.Equal("Unsupported", number.GetProperty("code").GetString());
            Assert.False(number.TryGetProperty("value", out _));

            var missing = new { targetId, elementId = Id("Missing") };
            var broken = await client.Tool("get_binding", missing);
            Assert.Equal("PathError", broken.GetProperty("bindingStatus").GetString());
            Assert.Equal("Order.Ttoal", broken.GetProperty("bindingPath").GetString());
            Assert.Equal("UnresolvedSource", broken.GetProperty("textState").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, broken.GetProperty("visibleText").ValueKind);
            Assert.Equal("StaleElement", (await client.Tool("get_binding", missing, success: false))
                .GetProperty("code").GetString());

            var commands = await client.Tool("get_ui_summary", new { targetId, kind = "commands" });
            var command = Assert.Single(commands.GetProperty("elements").EnumerateArray());
            Assert.Equal("", command.GetProperty("name").GetString());
            var readiness = await client.Tool("get_interaction_readiness",
                new { targetId, elementId = command.GetProperty("elementId").GetString() });
            Assert.False(readiness.GetProperty("commandEvaluated").GetBoolean());
            Assert.DoesNotContain("PrivateParameter", readiness.GetRawText());
            var info = readiness.GetProperty("commandBinding");
            Assert.Equal("Save", info.GetProperty("path").GetString());
            Assert.Equal("Active", info.GetProperty("status").GetString());
            Assert.True(info.GetProperty("hasCommand").GetBoolean());
            Assert.Equal("StaleElement", (await client.Tool("get_binding",
                new { targetId, elementId = amountId }, success: false)).GetProperty("code").GetString());

            // Discovery must remain stable while the listener finishes the previous request.
            using var watch = new CancellationTokenSource();
            var continuous = Task.Run(() =>
            {
                while (!watch.IsCancellationRequested)
                    if (!Enabled(app.Id)) return false;
                return true;
            });
            try
            {
                await client.Tool("disconnect", new { targetId });
                for (int i = 0; i < 8; i++)
                {
                    var reconnect = await client.Tool("connect", scope);
                    Assert.True(reconnect.GetProperty("reusedExistingHost").GetBoolean());
                    await client.Tool("disconnect", new { targetId = reconnect.GetProperty("targetId").GetString() });
                }
            }
            finally { watch.Cancel(); }
            Assert.True(await continuous, "The live selection disappeared between connections.");
            await using (var other = new Client())
            {
                await other.Initialize();
                var denied = await other.Tool("connect", scope, success: false);
                Assert.Equal("TargetNotEnabled", denied.GetProperty("code").GetString());
            }
            var again = await client.Tool("connect", scope);
            Assert.Equal("wpf-attach", again.GetProperty("mode").GetString());
            Assert.True(again.GetProperty("reusedExistingHost").GetBoolean());
            string next = again.GetProperty("targetId").GetString()!;
            Assert.NotEqual(next, targetId);
            await client.Tool("get_ui_summary", new { targetId }, success: false);
            await client.Tool("get_interaction_readiness", new { targetId = next, elementId }, success: false);
            await client.Tool("get_ui_summary", new { targetId = next });
            Assert.Equal("StaleElement", (await client.Tool("get_binding",
                new { targetId = next, elementId = amountId }, success: false)).GetProperty("code").GetString());
            selection.Kill();
            await selection.WaitForExitAsync();
            await Until(() => !Enabled(app.Id));
            await client.Tool("get_ui_summary", new { targetId = next }, success: false);
            var revoked = await client.Tool("connect", scope, success: false);
            Assert.Equal("TargetNotEnabled", revoked.GetProperty("code").GetString());
            app.Refresh();
            Assert.Equal(windowHandle, app.MainWindowHandle.ToInt64());
            Assert.False(client.HasWindow);
            Assert.True(app.CloseMainWindow());
            await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, app.ExitCode);
        }
        finally
        {
            if (selection is { HasExited: false }) selection.Kill();
            selection?.Dispose();
            if (!app.HasExited) app.Kill();
        }
    }

    [Theory]
    [InlineData("taskbarless")]
    [InlineData("ambiguous")]
    [InlineData("indicator")]
    public async Task WithoutTaskbarOnlyOneVisibleWpfWindowCanIdentifyTheMainWindow(string scenario)
    {
        await using var client = new Client();
        await client.Initialize();
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        string path = Path.Join(here.Parent!.Parent!.Parent!.Parent!.FullName, "WpfDevTools.Tests.TestApp",
            "bin", here.Parent.Name, here.Name, "WpfDevTools.Tests.TestApp.exe");
        using var app = Process.Start(new ProcessStartInfo(path, scenario)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true
        })!;
        try
        {
            var ready = await app.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(7));
            Assert.True(long.TryParse(ready, out long windowHandle) && windowHandle != 0);
            if (scenario == "indicator")
            {
                Assert.NotEqual(0, app.MainWindowHandle);
                Assert.NotEqual(windowHandle, app.MainWindowHandle.ToInt64());
            }
            else Assert.Equal(0, app.MainWindowHandle);
            using var selection = SelectProject(client, path);
            var receipt = await selection.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (scenario == "ambiguous")
            {
                Assert.Null(receipt);
                await selection.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, selection.ExitCode);
                Assert.False(Enabled(app.Id));
                return;
            }
            Assert.NotNull(receipt);
            var connected = await client.Tool("connect", new { processId = app.Id, windowHandle });
            Assert.Equal("wpf-attach", connected.GetProperty("mode").GetString());
            var health = await client.Tool("ping", new { targetId = connected.GetProperty("targetId").GetString() });
            Assert.Equal(windowHandle, health.GetProperty("windowHandle").GetInt64());
        }
        finally
        {
            app.StandardInput.Close();
            await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(0, app.ExitCode);
        }
    }

    [Fact]
    public async Task ShellExitRevokesTheProjectAndAmbiguousCopiesAreNotSelected()
    {
        await using var client = new Client();
        await client.Initialize();
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        string path = Path.Join(here.Parent!.Parent!.Parent!.Parent!.FullName, "WpfDevTools.Tests.TestApp",
            "bin", here.Parent.Name, here.Name, "WpfDevTools.Tests.TestApp.exe");
        using var app = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })!;
        using var twin = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })!;
        Process? shell = null;
        try
        {
            await Until(() =>
            {
                app.Refresh();
                twin.Refresh();
                return app.MainWindowHandle != 0 && twin.MainWindowHandle != 0;
            });
            using var refused = SelectProject(client, path);
            await refused.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, refused.ExitCode);
            Assert.False(Enabled(app.Id));
            Assert.False(Enabled(twin.Id));
            Assert.True(twin.CloseMainWindow());
            await twin.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));

            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-File");
            start.ArgumentList.Add(Path.Join(Path.GetDirectoryName(client.Executable), "Select-WpfDebugProject.ps1"));
            start.ArgumentList.Add(path);
            start.ArgumentList.Add("-ServerProcessId");
            start.ArgumentList.Add(client.HostId.ToString());
            shell = Process.Start(start)!;
            string? receipt = await shell.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("wpf-attach", receipt);
            Assert.True(Enabled(app.Id));
            using var duplicate = SelectProject(client, path);
            await duplicate.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, duplicate.ExitCode);
            var key = (await client.Tool("connect", new { })).GetProperty("targetId").GetString();
            shell.Kill();
            await shell.WaitForExitAsync();
            await Until(() => !Enabled(app.Id));
            await client.Tool("get_ui_summary", new { targetId = key }, success: false);
            Assert.False(app.HasExited);
        }
        finally
        {
            if (shell is { HasExited: false }) shell.Kill(entireProcessTree: true);
            shell?.Dispose();
            if (!twin.HasExited) twin.Kill();
            if (!app.HasExited) app.Kill();
        }
    }

    [Fact]
    public async Task SameServerCannotReserveTwoLiveProjects()
    {
        await using var client = new Client();
        await client.Initialize();
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        var tests = here.Parent!.Parent!.Parent!.Parent!;
        var source = Path.Join(tests.FullName, "WpfDevTools.Tests.TestApp");
        var bin = Path.Join(source, "bin", here.Parent.Name, here.Name);
        var copy = Path.Join(tests.Parent!.FullName, "tmp", "second-" + Guid.NewGuid().ToString("N"));
        var other = Directory.CreateDirectory(Path.Join(copy, "bin", here.Parent.Name, here.Name));
        const string app = "WpfDevTools.Tests.TestApp";
        File.Copy(Path.Join(source, app + ".csproj"), Path.Join(copy, app + ".csproj"));
        foreach (string suffix in new[] { ".exe", ".dll", ".pdb", ".deps.json", ".runtimeconfig.json" })
            File.Copy(Path.Join(bin, app + suffix), Path.Join(other.FullName, app + suffix));
        string first = Path.Join(bin, app + ".exe"), second = Path.Join(other.FullName, app + ".exe");
        using var a = Process.Start(new ProcessStartInfo(first) { UseShellExecute = false })!;
        using var b = Process.Start(new ProcessStartInfo(second) { UseShellExecute = false })!;
        Process? owner = null, denied = null;
        try
        {
            await Until(() =>
            {
                a.Refresh();
                b.Refresh();
                return a.MainWindowHandle != 0 && b.MainWindowHandle != 0;
            });
            owner = SelectProject(client, first);
            await Until(() => Enabled(a.Id));
            denied = SelectProject(client, second);
            await Until(() => denied.HasExited || Enabled(b.Id));
            Assert.False(Enabled(b.Id), "A second project was enabled on an already reserved host.");
            Assert.Equal(1, denied.ExitCode);
            var opened = await client.Tool("connect", new { });
            Assert.Equal("wpf-attach", opened.GetProperty("mode").GetString());
            Assert.True(Enabled(a.Id));
            Assert.True(a.CloseMainWindow());
            await owner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var next = SelectProject(client, second);
            await Until(() => Enabled(b.Id));
            Assert.True(b.CloseMainWindow());
            await next.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (owner is { HasExited: false }) owner.Kill();
            if (denied is { HasExited: false }) denied.Kill();
            owner?.Dispose();
            denied?.Dispose();
            if (!a.HasExited) a.Kill();
            if (!b.HasExited) b.Kill();
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 120 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private static bool Enabled(int appId) =>
        Directory.EnumerateFiles(@"\\.\pipe\", $"WpfDevTools.Inspector.v1.{appId}.*").Any();

    private static Process SelectProject(Client client, string appPath)
    {
        var start = new ProcessStartInfo(client.Executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("--select-wpf-project");
        start.ArgumentList.Add(appPath);
        start.ArgumentList.Add(client.HostId.ToString());
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        return Process.Start(start)!;
    }
}
