using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WpfDevTools.Inspector;

internal sealed record PeerIdentity(SecurityIdentifier User, SecurityIdentifier Integrity)
{
    private enum TokenInformation { User = 1, IntegrityLevel = 25 }

    internal bool Allows(PeerIdentity? candidate) => this == candidate;

    internal static PeerIdentity? Read(Process process)
    {
        const uint query = 0x0008;
        if (!OpenProcessToken(process.SafeHandle, query, out var token)) return null;
        using (token)
        {
            var user = ReadSid(token, TokenInformation.User);
            var level = ReadSid(token, TokenInformation.IntegrityLevel);
            return user == null || level == null ? null : new(user, level);
        }
    }

    private static SecurityIdentifier? ReadSid(SafeAccessTokenHandle token, TokenInformation info)
    {
        // TOKEN_USER and TOKEN_MANDATORY_LABEL both start with SID_AND_ATTRIBUTES.
        // SecurityIdentifier copies the SID before this buffer is released.
        const int capacity = 256;
        var buffer = Marshal.AllocHGlobal(capacity);
        try
        {
            if (!GetTokenInformation(token, info, buffer, capacity, out int length) || length < IntPtr.Size)
                return null;
            nint sid = Marshal.ReadIntPtr(buffer);
            return sid == 0 ? null : new SecurityIdentifier(sid);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, TokenInformation info,
        nint buffer, int size, out int length);
}
