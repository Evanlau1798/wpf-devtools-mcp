using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server.WinUI;

internal sealed record ExistingWindow(int ServerId, long ServerStarted, long Expires, string Root)
{
    internal bool IsCurrent() =>
        ServerId == Environment.ProcessId && Expires - Environment.TickCount64 is > 0 and <= 1_800_000 &&
        WinUiResponse.ValidHandle(Root) && PeerProcess.FromId(ServerId)?.Started == ServerStarted;
}

// Written only by the companion launcher in the trusted local installation.
// The launcher holds the lease open with DeleteOnClose for its own lifetime.
internal sealed record WinUiLease(int Id, long Started, string Executable, long Window, string Cli,
    ExistingWindow? Existing = null)
{
    internal WindowEndpoint Endpoint => new(new PeerProcess(Id, Started, Executable), Window);

    internal static Dictionary<string, WinUiLease> Discover()
    {
        var choices = new Dictionary<string, WinUiLease>();
        // Older servers must never interpret a window selection as a full launch.
        foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "winui-*.lease")
                     .Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "existing-winui-*.lease")))
        {
            if (TryRead(file) is not { } entry || !entry.Endpoint.IsCurrent()) continue;
            if (choices.Count == 32) throw new WinUiFault("TooManyWindows");
            choices.Add(file, entry);
        }
        return choices;
    }

    private static WinUiLease? TryRead(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is < 1 or > 8192) return null;
            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var entry = JsonSerializer.Deserialize<WinUiLease>(bytes);
            bool existing = Path.GetFileName(file).StartsWith("existing-winui-", StringComparison.OrdinalIgnoreCase);
            return entry is { Id: > 0, Started: > 0, Window: > 0 } &&
                (existing ? entry.Existing?.IsCurrent() == true : entry.Existing == null) &&
                Local(entry.Cli) && Local(entry.Executable) && Path.GetFileName(entry.Cli) == "winapp.exe"
                ? entry : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static bool Local(string? path) => !string.IsNullOrEmpty(path) &&
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal);

    internal void Check(string file, Process app)
    {
        if (app.HasExited || this != TryRead(file) || !Endpoint.IsCurrent() || !SingleVisibleWindow())
            throw new WinUiFault("WinUiWindowChanged");
    }

    private bool SingleVisibleWindow()
    {
        int count = 0;
        bool only = EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == Id)
                return hwnd == Window && ++count == 1;
            return true;
        }, 0);
        return only && count == 1;
    }

    private delegate bool Callback(nint hwnd, nint data);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Callback callback, nint data);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int id);
}
