using System.IO.Pipes;
using System.Windows;
using System.Windows.Interop;

namespace WpfDevTools.Inspector;

internal sealed partial record WindowEndpoint
{
    internal static async Task ListenAsync(Window window,
        string serverExecutable, CancellationToken stop, bool debugLaunch = false,
        ProjectSelection? selection = null)
    {
        window.VerifyAccess();
        var self = PeerProcess.FromId(Environment.ProcessId);
        var handle = new WindowInteropHelper(window).Handle.ToInt64();
        if (!window.IsLoaded || handle == 0 || self is null)
            throw new InvalidOperationException("Start inspection after the window has loaded.");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var endpoint = new WindowEndpoint(self, handle, selection?.Server.Id);
        bool reused = false;
        window.Closed += OnClosed;
        try
        {
            // Discovery uses the pipe name. Keep the name reserved between sessions.
            using var pipe = new NamedPipeServerStream(endpoint.PipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly |
                PipeOptions.FirstPipeInstance);
            while (!lifetime.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(lifetime.Token);
                if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int id) &&
                    PeerProcess.FromId(id) is { } requester && endpoint.IsCurrent() &&
                    (selection == null || requester == selection.Server))
                {
                    await InspectionSession.ServeAsync(pipe, window, () =>
                        StringComparer.OrdinalIgnoreCase.Equals(serverExecutable, requester.Executable) &&
                        requester == PeerProcess.FromId(id) && endpoint.IsCurrent() && window.IsVisible &&
                        (selection == null || selection.IsCurrent(window)),
                        lifetime.Token, debugLaunch, selection == null ? null : reused);
                    reused = true;
                }
                if (!lifetime.IsCancellationRequested) pipe.Disconnect();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            window.Closed -= OnClosed;
        }

        void OnClosed(object? sender, EventArgs args) => lifetime.Cancel();
    }
}
