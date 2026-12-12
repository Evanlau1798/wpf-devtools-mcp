using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Automation;

namespace WpfDevTools.Mcp.Server.WinUI;

// UI Automation providers are synchronous and may stop responding. A short-lived
// child can be reaped on cancellation without leaving a reader on the thread pool.
internal static class ExposureCheck
{
    private sealed record Request(string LeaseName, int Id, long Started, long Window, string AutomationId);

    internal static async Task<bool> Run(string file, WinUiLease lease, string key, CancellationToken token)
    {
        var request = new Request(Path.GetFileName(file), lease.Id, lease.Started, lease.Window, key);
        var data = JsonSerializer.SerializeToUtf8Bytes(request);
        var executable = Path.Combine(AppContext.BaseDirectory, "WpfDevTools.Mcp.Server.exe");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--check-exposure" }
        };
        token.ThrowIfCancellationRequested();
        using var child = Process.Start(start) ?? throw new WinUiFault("WinAppFailed");
        try
        {
            await child.StandardInput.BaseStream.WriteAsync(data, token);
            child.StandardInput.Close();
        }
        catch
        {
            await QueryProcess.Reap(child, child.Kill);
            throw;
        }
        return await Wait(child, token);
    }

    internal static async Task<bool> Wait(Process child, CancellationToken token)
    {
        try
        {
            await child.WaitForExitAsync(token);
            return child.ExitCode == 0;
        }
        finally { await QueryProcess.Reap(child, child.Kill); }
    }

    internal static int Worker()
    {
        // Bound orphan lifetime even if the host exits abruptly during a provider call.
        using var timer = new Timer(_ => Environment.Exit(2), null, 5000, Timeout.Infinite);
        try
        {
            byte[] data = new byte[4097];
            int bytes = Console.OpenStandardInput().ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            if (bytes == data.Length) return 2;
            var request = JsonSerializer.Deserialize<Request>(data.AsSpan(0, bytes));
            if (request is not { AutomationId.Length: > 0 and <= 128, LeaseName: { } name } ||
                name != Path.GetFileName(name)) return 2;
            string path = Path.Combine(AppContext.BaseDirectory, name);
            if (!WinUiLease.Discover().TryGetValue(path, out var lease) || lease.Id != request.Id ||
                lease.Started != request.Started || lease.Window != request.Window) return 2;
            using var app = Process.GetProcessById(lease.Id);
            lease.Check(path, app);
            var window = AutomationElement.FromHandle((nint)lease.Window);
            var matches = window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, request.AutomationId));
            if (matches.Count != 1) return 1;
            var current = matches[0].Current;
            var bounds = current.BoundingRectangle;
            bool visible = current.ProcessId == lease.Id && current.ControlType == ControlType.Text &&
                !current.IsPassword && !current.IsOffscreen && bounds.Width > 0 && bounds.Height > 0 &&
                window.Current.BoundingRectangle.IntersectsWith(bounds);
            lease.Check(path, app);
            return visible ? 0 : 1;
        }
        catch (Exception) { return 2; } // The worker exposes an exit code only.
    }
}
