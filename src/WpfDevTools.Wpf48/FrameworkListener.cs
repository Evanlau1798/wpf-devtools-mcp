using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;

namespace WpfDevTools.Inspector;

internal sealed partial record WindowEndpoint
{
    internal static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop) =>
        ListenCore(window, serverExecutable, stop, false, null, null);

    // CLR4 sets FILE_FLAG_FIRST_PIPE_INSTANCE for a single instance. Limit access to local logons.
    private static NamedPipeServerStream Open(string name, PipeDirection direction)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User!;
        var access = new PipeSecurity();
        access.SetAccessRuleProtection(true, false);
        access.SetOwner(sid);
        access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        access.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
        return new NamedPipeServerStream(name, direction, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
            4096, 4096, access);
    }
}
