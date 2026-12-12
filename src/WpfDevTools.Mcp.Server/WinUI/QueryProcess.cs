using System.Diagnostics;

namespace WpfDevTools.Mcp.Server.WinUI;

internal static class QueryProcess
{
    internal static async Task Reap(Process child, Action terminate)
    {
        if (child.HasExited) return;
        // Cancellation limits the query. Keep the session gate until the OS
        // confirms exit, even when termination was delayed or raced with exit.
        try { terminate(); }
        catch (InvalidOperationException) when (child.HasExited) { }
        finally { await child.WaitForExitAsync(CancellationToken.None); }
    }
}
