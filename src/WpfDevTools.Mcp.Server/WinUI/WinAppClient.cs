using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed partial class WinAppClient : IWinUiProbe, IDisposable
{
    private readonly string leaseFile;
    private readonly WinUiLease lease;
    private readonly Process app;
    private readonly FileStream executable;
    private readonly long connected = Environment.TickCount64;
    private string root = "";
    internal string CliVersion { get; private set; } = string.Empty;
    internal bool? ExternalMutation { get; private set; }

    private WinAppClient(string file, WinUiLease entry)
    {
        leaseFile = file;
        lease = entry;
        app = Process.GetProcessById(entry.Id);
        try
        {
            _ = app.SafeHandle; // Keep the original process identity alive during CLI calls.
            Check();
            executable = File.Open(entry.Cli, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch { app.Dispose(); throw; }
    }

    internal static async Task<WinAppClient> Connect(string path, WinUiLease entry, CancellationToken token)
    {
        if (!File.Exists(entry.Cli)) throw new WinUiFault("WinAppMissing");
        var client = new WinAppClient(path, entry);
        try
        {
            client.CliVersion = Convert.ToHexString(await SHA256.HashDataAsync(client.executable, token)) switch
            {
                "2F39DE49B8AE37017D1C7B168883834F7A7EB607FACC8C1DE62AB114454892E7" => "0.8.0",
                "634C2A09F694EAE49FAB27AD9ADEAFBAE6E5D2B9C37B4912A5DE76E5FCFC943C" => "0.9.0",
                _ => throw new WinUiFault("WinAppVersion")
            };
            client.root = (await client.Surface(token)).Root;
            if (entry.PinnedRoot is { } pinned && client.root != pinned) throw new WinUiFault("WinUiWindowChanged");
            if (entry.Existing != null)
            {
                using var reply = await client.Call("DevTools.negotiate", [], token);
                var result = reply.RootElement.GetProperty("result");
                if (result.GetProperty("processId").GetInt32() != entry.Id ||
                    !result.GetProperty("protocolVersion").ValueEquals("0"))
                    throw new WinUiFault();
                client.ExternalMutation = result.GetProperty("mutation").GetBoolean();
                await client.ProbeSurface(token);
            }
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    public void Dispose()
    {
        executable.Dispose();
        app.Dispose();
    }

    private void Check()
    {
        if (Environment.TickCount64 - connected >= 1_800_000) throw new WinUiFault("WinUiWindowChanged");
        lease.Check(leaseFile, app);
    }

    internal async Task<(int ProcessId, long Window, double ProcessStartMs, double CliElapsedMs)>
        ProbeSurface(CancellationToken token)
    {
        var surface = await Surface(token);
        if (surface.Root != root) throw new WinUiFault("WinUiWindowChanged");
        return (lease.Id, lease.Window, surface.ProcessStartMs, surface.CliElapsedMs);
    }

    private async Task<(string Root, double ProcessStartMs, double CliElapsedMs)> Surface(CancellationToken token)
    {
        var call = await RunCli("Surface.list", [], token);
        using var doc = call.Document;
        return (WinAppWire.Root(doc, lease.Window), call.ProcessStartMs, call.CliElapsedMs);
    }

    public async Task<FieldPath> Locate(string name, string automationId, CancellationToken token)
    {
        // The original surface root is pinned at connect. The native call intersects
        // it with the HWND, and Locate rejects a different or incomplete root.
        using var doc = await Call("VisualTree.enumerate", ["root=" + root], token);
        return WinUiResponse.Locate(doc.RootElement.GetProperty("result"), root, name, automationId);
    }

    internal async Task<int> CountVisuals(FieldPath? path, CancellationToken token)
    {
        await ProbeSurface(token);
        using var doc = await Call("VisualTree.enumerate", ["root=" + root], token);
        int count = WinUiResponse.Count(doc.RootElement.GetProperty("result"), root, path);
        if (path != null)
        {
            await VerifyKey(path, token);
            if (await Locate(path.Field.Name, path.AutomationId, token) != path)
                throw new WinUiFault("StaleElement");
            await VerifyKey(path, token);
        }
        await ProbeSurface(token);
        return count;
    }

    public async Task VerifyKey(FieldPath path, CancellationToken token)
    {
        using var doc = await Project(path.Field, path.Parent.Handle,
            """fields:=["AutomationProperties.AutomationId"]""", token);
        WinUiResponse.Project(doc.RootElement.GetProperty("result"), path.Field, path.Parent.Handle,
            path.AutomationId, WinUiProjection.Key);
    }

    public async Task<string> Query(VisualNode node, string? parent, string? key, CancellationToken token,
        WinUiProjection projection = WinUiProjection.Visibility)
    {
        // Only numeric handles from the validated tree are sent. Never pass UI names,
        // text, AutomationIds or caller-provided methods to the command line.
        const string visibility = """fields:=["Visibility"]""";
        const string identity = """fields:=["Visibility","AutomationProperties.AutomationId"]""";
        const string text = """fields:=["Visibility","AutomationProperties.AutomationId","Text"]""";
        var fields = key == null ? visibility :
            projection is WinUiProjection.Text or WinUiProjection.TextBinding ? text : identity;
        using var doc = await Project(node, parent, fields, token);
        return WinUiResponse.Project(doc.RootElement.GetProperty("result"), node, parent, key, projection);
    }

    private Task<JsonDocument> Project(VisualNode node, string? parent, string fields, CancellationToken token) =>
        Call("VisualTree.query", ["root=" + (parent ?? root), "rootHandle=" + node.Handle,
            "depth:=0", "authored:=false", "mode=many", fields], token);

    public async Task<bool> IsOnScreen(string automationId, CancellationToken token)
    {
        Check();
        bool visible = await ExposureCheck.Run(leaseFile, lease, automationId, token);
        Check();
        return visible;
    }

    private async Task<JsonDocument> Call(string method, string[] criteria, CancellationToken token) =>
        (await RunCli(method, criteria, token)).Document;

    internal static ProcessStartInfo Command(WinUiLease lease, string method, string[] criteria)
    {
        // A late connection has no startup hook or launch-time source information.
        if (lease.Existing != null && method is not ("Surface.list" or "DevTools.negotiate" or
            "VisualTree.enumerate" or "Layout.get"))
            throw new WinUiFault("ExistingWindowOnly");
        var start = new ProcessStartInfo(lease.Cli)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(lease.Cli)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "devtools", "call", method, "-a", lease.Id.ToString(CultureInfo.InvariantCulture) }
        };
        // Keep the full single-surface check. A window filter both hides extra surfaces
        // and makes WinApp 0.8/0.9 traverse the visual tree on each heartbeat.
        if (method != "Surface.list")
            start.ArgumentList.Add("window=" + lease.Window.ToString(CultureInfo.InvariantCulture));
        foreach (string arg in criteria) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--json");
        start.Environment["WINAPP_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return start;
    }

    private async Task<(JsonDocument Document, double ProcessStartMs, double CliElapsedMs)>
        RunCli(string method, string[] criteria, CancellationToken token)
    {
        var start = Command(lease, method, criteria);

        Check();
        token.ThrowIfCancellationRequested();
        // Process.Start returning is not a CLI-ready signal. Time creation inside the full call.
        var started = Stopwatch.GetTimestamp();
        using var child = Process.Start(start) ?? throw new WinUiFault("WinAppFailed");
        double creationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        child.StandardInput.Close();
        try
        {
            // Do not persist stderr, include it in exceptions, or log raw protocol replies.
            var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var bytes = await WinAppWire.Collect(child.StandardOutput.BaseStream,
                method == "VisualTree.enumerate" ? 4_194_304 : 32_768, token);
            await child.WaitForExitAsync(token);
            await drain;
            double cliMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Check();
            return (WinAppWire.Parse(bytes, child.ExitCode, lease.Id, method), creationMs, cliMs);
        }
        finally
        {
            await QueryProcess.Reap(child, child.Kill);
        }
    }
}
