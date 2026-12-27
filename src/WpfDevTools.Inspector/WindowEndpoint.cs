using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WpfDevTools.Inspector;

internal sealed record PeerProcess(int Id, long Started, string Executable)
{
    internal static PeerProcess? FromId(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (process.HasExited || Identity?.Allows(PeerIdentity.Read(process)) != true ||
                !ProcessIdToSessionId(id, out int session) || session != Session ||
                ImagePath(process) is not { } path)
                return null;
            var result = new PeerProcess(id, process.StartTime.ToFileTimeUtc(), path);
            return process.HasExited ? null : result;
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return null;
        }
#if NETFRAMEWORK
        // CLR4 can return a partially initialized ProcessModule during startup or shutdown.
        catch (NullReferenceException) { return null; }
#endif
    }

    private static string? ImagePath(Process process)
    {
#if NETFRAMEWORK
        // A WOW64 app cannot enumerate the x64 server's modules. Query the process handle directly.
        if (!Environment.Is64BitProcess)
        {
            var buffer = new System.Text.StringBuilder(512);
            int size = buffer.Capacity;
            if (!QueryFullProcessImageName(process.SafeHandle, 0, buffer, ref size))
            {
                const int insufficientBuffer = 122;
                if (Marshal.GetLastWin32Error() != insufficientBuffer) return null;
                size = buffer.EnsureCapacity(32768);
                if (!QueryFullProcessImageName(process.SafeHandle, 0, buffer, ref size)) return null;
            }
            return size > 0 && size == buffer.Length ? buffer.ToString() : null;
        }
#endif
        return process.MainModule?.FileName;
    }

#if NETFRAMEWORK
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags,
        System.Text.StringBuilder path, ref int size);
#endif

    // Process.SessionId on each fresh peer can enumerate all processes on the UI thread.
    [DllImport("kernel32.dll")]
    private static extern bool ProcessIdToSessionId(int processId, out int sessionId);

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

internal sealed partial record WindowEndpoint(PeerProcess Owner, long Handle, int? SelectedServer = null)
{
    private const string Prefix = "WpfDevTools.Inspector.v1.";
    private string PipeName => $"{Prefix}{Owner.Id}.{Handle}" +
        (SelectedServer is int id ? "." + id : "");

    internal bool IsCurrent() => Handle != 0 && Owner == PeerProcess.FromId(Owner.Id) &&
        GetWindowThreadProcessId((nint)Handle, out int pid) != 0 && pid == Owner.Id;

#if !NETFRAMEWORK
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

    internal Task<NamedPipeClientStream> ConnectAsync(CancellationToken cancellation) =>
        ConnectPipeAsync(PipeName, cancellation);

    internal async Task<NamedPipeClientStream> ConnectPipeAsync(string name, CancellationToken cancellation)
    {
        if (!IsCurrent()) throw new InvalidOperationException("The selected window is no longer available.");
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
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

#endif

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out int processId);
}
