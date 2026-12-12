using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed partial class WinAppClient : IWinUiProbe, IDisposable
{
    private const string Digest = "2F39DE49B8AE37017D1C7B168883834F7A7EB607FACC8C1DE62AB114454892E7";
    private readonly string leaseFile;
    private readonly WinUiLease lease;
    private readonly Process app;
    private readonly FileStream executable;
    private readonly long connected = Environment.TickCount64;
    private string root = "";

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
            if (Convert.ToHexString(await SHA256.HashDataAsync(client.executable, token)) != Digest)
                throw new WinUiFault("WinAppVersion");
            client.root = await client.Surface(token);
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

    internal async Task<(int ProcessId, long Window)> ProbeSurface(CancellationToken token)
    {
        if (await Surface(token) != root) throw new WinUiFault("WinUiWindowChanged");
        return (lease.Id, lease.Window);
    }

    private async Task<string> Surface(CancellationToken token)
    {
        using var doc = await Call("Surface.list", [], token);
        return WinAppWire.Root(doc, lease.Window);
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

    private async Task<JsonDocument> Call(string method, string[] criteria, CancellationToken token)
    {
        var start = new ProcessStartInfo(lease.Cli)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(lease.Cli)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "devtools", "call", method, "-a", lease.Id.ToString(CultureInfo.InvariantCulture) }
        };
        if (method != "Surface.list") start.ArgumentList.Add("window=" + lease.Window.ToString(CultureInfo.InvariantCulture));
        foreach (string arg in criteria) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--json");
        start.Environment["WINAPP_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        Check();
        token.ThrowIfCancellationRequested();
        using var child = Process.Start(start) ?? throw new WinUiFault("WinAppFailed");
        child.StandardInput.Close();
        try
        {
            // Do not persist stderr, include it in exceptions, or log raw protocol replies.
            var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var bytes = await WinAppWire.Collect(child.StandardOutput.BaseStream,
                method == "VisualTree.enumerate" ? 4_194_304 : 32_768, token);
            await child.WaitForExitAsync(token);
            await drain;
            Check();
            return WinAppWire.Parse(bytes, child.ExitCode, lease.Id, method);
        }
        finally
        {
            await QueryProcess.Reap(child, child.Kill);
        }
    }
}
