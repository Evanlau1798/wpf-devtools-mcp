using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

// The developer job, the selected MCP host and the window must all stay alive.
// Nothing in an MCP request can create or transfer this selection.
internal sealed record ProjectSelection(WindowEndpoint App, PeerProcess Controller, PeerProcess Server,
    PeerProcess Job, Guid Build)
{
    internal static string Channel(int pid) => $"WpfDevTools.Selection.v1.{pid}";
    internal static Guid CurrentBuild => typeof(ProjectSelection).Assembly.ManifestModule.ModuleVersionId;

    internal bool IsCurrent(Window window) =>
        ReferenceEquals(Application.Current?.MainWindow, window) &&
        new WindowInteropHelper(window).Handle.ToInt64() == App.Handle &&
        Controller == PeerProcess.FromId(Controller.Id) && Server == PeerProcess.FromId(Server.Id) &&
        Job == PeerProcess.FromId(Job.Id);

    internal static void TryAccept()
    {
        // Keep all work off the runtime diagnostic thread.
        _ = Task.Run(() => AcceptAsync(Path.Join(Path.GetDirectoryName(typeof(ProjectSelection).Assembly.Location),
            "WpfDevTools.Mcp.Server.exe"), CurrentBuild));
    }

    internal static async Task AcceptAsync(string serverFile, Guid build)
    {
        try
        {
#if NET8_0
            if (!StoredValue.Available) return;
#endif
            if (Application.Current is not { } app ||
                Assembly.GetEntryAssembly()?.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true)
                return;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var token = limit.Token;
            using var control = new NamedPipeClientStream(".", Channel(Environment.ProcessId), PipeDirection.InOut,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await control.ConnectAsync(2000, token).ConfigureAwait(false);

            if (!WindowEndpoint.GetNamedPipeServerProcessId(control.SafePipeHandle, out int pid) ||
                PeerProcess.FromId(pid) is not { } controller ||
                !StringComparer.OrdinalIgnoreCase.Equals(controller.Executable, serverFile))
                return;
            var selection = await InspectionProtocol.ReadAsync<ProjectSelection>(control, token).ConfigureAwait(false);
            if (selection.Controller != controller || selection.Build != build ||
                selection.Server.Executable != controller.Executable || selection.Server.Id == pid ||
                selection.App.Owner != PeerProcess.FromId(Environment.ProcessId) ||
                selection.App.SelectedServer != null || !selection.App.IsCurrent())
                return;

            using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            using var cancelOnTimeout = token.Register(lifetime.Cancel);
            var watch = ObserveClosure(control, lifetime);
            try
            {
                var listening = await app.Dispatcher.InvokeAsync(() =>
                {
                    if (app.MainWindow is not { IsLoaded: true, IsVisible: true } window ||
                        !selection.IsCurrent(window)) return Task.CompletedTask;
                    return WindowEndpoint.ListenAsync(window, serverFile, lifetime.Token, selection: selection);
                }, DispatcherPriority.Background, lifetime.Token).Task.WaitAsync(token).ConfigureAwait(false);
                if (listening.IsCompleted) { await listening.ConfigureAwait(false); return; }
                await InspectionProtocol.WriteAsync(control, build, token).ConfigureAwait(false);
                limit.CancelAfter(Timeout.InfiniteTimeSpan);
                await listening.ConfigureAwait(false);
            }
            finally
            {
                lifetime.Cancel();
                await watch.ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // A failed development session must never surface in the app's dispatcher.
            // The selection job sees a closed pipe and reports failure to its caller.
        }
    }

    private static async Task ObserveClosure(Stream control, CancellationTokenSource lifetime)
    {
        try { await control.ReadAsync(new byte[1], lifetime.Token).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { lifetime.Cancel(); }
    }
}
