using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

// One snapshot per distinct, already scoped process in this listing only.
internal sealed class ProcessListing(CancellationToken cancellation)
{
    private readonly Dictionary<PeerProcess, (string? Architecture, string? Module, bool? Package)> seen = [];

    internal sealed record Row(int ProcessId, long WindowHandle, string ExecutableName,
        string? Architecture, string? RuntimeModule, bool? HasPackageIdentity,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Sources);

    internal Row Describe(WindowEndpoint window, string[]? sources = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var owner = window.Owner;
        if (!seen.TryGetValue(owner, out var facts))
            seen[owner] = facts = Read(owner);
        cancellation.ThrowIfCancellationRequested();
        return new(owner.Id, window.Handle, Path.GetFileName(owner.Executable), facts.Architecture, facts.Module,
            facts.Package, sources);
    }

    private static (string?, string?, bool?) Read(PeerProcess peer)
    {
        try
        {
            using var process = Process.GetProcessById(peer.Id);
            if (process.StartTime.ToFileTimeUtc() != peer.Started || process.HasExited) return default;
            string? architecture = null;
            if (IsWow64Process2(process.SafeHandle, out ushort guest, out ushort native))
                architecture = (guest == 0 ? native : guest) switch
                {
                    0x014c => "X86", 0x8664 => "X64", 0xaa64 => "Arm64", 0x01c4 => "Arm",
                    _ => null
                };

            // Module names are hints only. Never open a target-supplied path for version data.
            string? module = null;
            try
            {
                foreach (ProcessModule item in process.Modules)
                {
                    var name = item.ModuleName;
                    if (name.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase)) name = "coreclr.dll";
                    else if (name.Equals("clr.dll", StringComparison.OrdinalIgnoreCase)) name = "clr.dll";
                    else continue;
                    if (module != null) { module = null; break; }
                    module = name;
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { module = null; }
            // Ask only for the required length. No package name is copied into the server.
            uint length = 0;
            bool? identity = GetPackageFullName(process.SafeHandle, ref length, IntPtr.Zero) switch
            {
                122 when length > 1 => true, // ERROR_INSUFFICIENT_BUFFER
                15700 => false, // APPMODEL_ERROR_NO_PACKAGE
                _ => null
            };
            return process.HasExited ? default : (architecture, module, identity);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
            or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetPackageFullName(SafeProcessHandle process, ref uint length, IntPtr name);

    [DllImport("kernel32.dll")]
    private static extern bool IsWow64Process2(SafeProcessHandle process, out ushort guest, out ushort native);
}
