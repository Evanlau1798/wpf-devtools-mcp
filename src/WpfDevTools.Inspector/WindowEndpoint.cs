using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace WpfDevTools.Inspector;

internal sealed record PeerProcess(int Id, long Started, string Executable)
{
    internal static PeerProcess? FromId(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (process.SessionId != Session || process.HasExited ||
                Identity?.Allows(PeerIdentity.Read(process)) != true ||
                process.MainModule?.FileName is not { } path)
                return null;
            var result = new PeerProcess(id, process.StartTime.ToFileTimeUtc(), path);
            return process.HasExited ? null : result;
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private static readonly int Session = CurrentSession();

    private static readonly PeerIdentity? Identity = CurrentIdentity();

    private static PeerIdentity? CurrentIdentity()
    {
        using var current = Process.GetCurrentProcess();
        return PeerIdentity.Read(current);
    }

    private static int CurrentSession()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }
}

internal sealed record WindowEndpoint(PeerProcess Owner, long Handle, int? SelectedServer = null)
{
    private const string Prefix = "WpfDevTools.Inspector.v1.";
    private string PipeName => $"{Prefix}{Owner.Id}.{Handle}" +
        (SelectedServer is int id ? "." + id : "");

    internal bool IsCurrent() => Handle != 0 && Owner == PeerProcess.FromId(Owner.Id) &&
        GetWindowThreadProcessId((nint)Handle, out int pid) != 0 && pid == Owner.Id;

    internal static IReadOnlyList<WindowEndpoint> Discover()
    {
        var result = new List<WindowEndpoint>();
        foreach (string path in Directory.EnumerateFiles(@"\\.\pipe\", Prefix + "*"))
        {
            string name = Path.GetFileName(path);
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var parts = name[Prefix.Length..].Split('.');
            if (parts.Length is not (2 or 3) ||
                parts.Length == 3 && parts[2] != Environment.ProcessId.ToString() ||
                !int.TryParse(parts[0], out int pid) ||
                !long.TryParse(parts[1], out long handle) || PeerProcess.FromId(pid) is not { } peer)
                continue;
            var choice = new WindowEndpoint(peer, handle, parts.Length == 3 ? Environment.ProcessId : null);
            if (name == choice.PipeName && choice.IsCurrent())
                result.Add(choice);
        }
        return result;
    }

    internal async Task<NamedPipeClientStream> ConnectAsync(CancellationToken cancellation)
    {
        if (!IsCurrent()) throw new InvalidOperationException("The selected window is no longer available.");
        var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            await client.ConnectAsync(2000, cancellation).ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out int pid) || pid != Owner.Id || !IsCurrent())
                throw new InvalidOperationException("The endpoint no longer belongs to the selected app.");
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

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

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out int processId);
}
