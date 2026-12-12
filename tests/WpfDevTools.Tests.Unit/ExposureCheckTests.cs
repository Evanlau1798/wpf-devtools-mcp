using System.Diagnostics;
using System.IO;
using WpfDevTools.Mcp.Server.WinUI;
using Xunit;

namespace WpfDevTools.Tests.Unit;

[Collection("MCP process")]
public sealed class ExposureCheckTests
{
    [Fact]
    public async Task CleanupWaitsForConfirmedExitEvenAfterTwoSeconds()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "WpfDevTools.Mcp.Server.exe");
        using var child = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        try
        {
            // Model a termination request that is acknowledged before the process actually exits.
            bool requested = false;
            Task cleanup = QueryProcess.Reap(child, () => requested = true);
            Assert.True(requested);
            await Task.Delay(2300);
            Assert.False(child.HasExited);
            Assert.False(cleanup.IsCompleted, "The operation could release its gate before child exit.");
            child.StandardInput.Close();
            await cleanup.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(child.HasExited);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task CancellationReapsBlockedProbeBeforeReturning()
    {
        // A worker waiting on its private input pipe is deterministic even on a fast machine.
        var executable = Path.Combine(AppContext.BaseDirectory, "WpfDevTools.Mcp.Server.exe");
        using var child = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "--check-exposure" }
        })!;
        try
        {
            using var cancelled = new CancellationTokenSource();
            var waiting = ExposureCheck.Wait(child, cancelled.Token);
            Assert.False(child.HasExited);
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.True(child.HasExited, "The visibility check survived cancellation.");
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
