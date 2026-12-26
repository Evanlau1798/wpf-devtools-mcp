using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Interop;

namespace WpfDevTools.Inspector;

internal sealed partial record WindowEndpoint
{
    // Keep the v1 data pipe unchanged for old clients. This second name is a lifetime
    // marker only: neither discovery nor selection ever connects to it.
    private string RegistrationPrefix => $"WpfDevTools.WpfChoice.v1.{Owner.Id}.{Handle}.{SelectedServer ?? 0}.";

#if !NETFRAMEWORK
    internal Guid? Registration()
    {
        string prefix = RegistrationPrefix;
        Guid? found = null;
        foreach (string path in Directory.EnumerateFiles(@"\\.\pipe\", prefix + "*"))
        {
            string name = Path.GetFileName(path);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[prefix.Length..], "N", out var value) || value == Guid.Empty || found.HasValue)
                throw new InvalidDataException("Ambiguous WPF window registration.");
            found = value;
        }
        return found;
    }

    private static NamedPipeServerStream Open(string name, PipeDirection direction) =>
        new(name, direction, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly |
            PipeOptions.FirstPipeInstance | (direction == PipeDirection.InOut ? PipeOptions.Asynchronous : 0));

    internal static Task ListenAsync(Window window,
        string serverExecutable, CancellationToken stop, bool debugLaunch = false,
        ProjectSelection? selection = null) =>
        ListenCore(window, serverExecutable, stop, debugLaunch, selection?.Server,
            selection == null ? null : () => selection.IsCurrent(window));
#endif

    private static async Task ListenCore(Window window, string serverExecutable, CancellationToken stop,
        bool debugLaunch, PeerProcess? server, Func<bool>? currentSelection)
    {
        window.VerifyAccess();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var self = PeerProcess.FromId(process.Id);
        var handle = new WindowInteropHelper(window).Handle.ToInt64();
        if (!window.IsLoaded || handle == 0 || self is null)
            throw new InvalidOperationException("Start inspection after the window has loaded.");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop, CancellationToken.None);
        var endpoint = new WindowEndpoint(self, handle, server?.Id);
        bool reused = false;
        window.Closed += OnClosed;
        try
        {
            // Reserve the marker before offering the listener, release it after the listener.
            using var marker = Open(endpoint.RegistrationPrefix + Guid.NewGuid().ToString("N"), PipeDirection.In);
            // Discovery uses the pipe name. Keep the name reserved between sessions.
            using var pipe = Open(endpoint.PipeName, PipeDirection.InOut);
            while (!lifetime.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(lifetime.Token);
                if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int id) &&
                    PeerProcess.FromId(id) is { } requester && endpoint.IsCurrent() &&
                    (server == null || requester == server))
                {
                    await InspectionSession.ServeAsync(pipe, window, () =>
                        StringComparer.OrdinalIgnoreCase.Equals(serverExecutable, requester.Executable) &&
                        requester == PeerProcess.FromId(id) && endpoint.IsCurrent() && window.IsVisible &&
                        (currentSelection == null || currentSelection()),
                        lifetime.Token, debugLaunch, server == null ? null : reused);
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
