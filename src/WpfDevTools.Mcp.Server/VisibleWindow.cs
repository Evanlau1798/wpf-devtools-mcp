using System.Runtime.InteropServices;

namespace WpfDevTools.Mcp.Server;

internal static class VisibleWindow
{
    internal static nint WpfCandidate(int processId, nint reported) =>
        reported != 0 && IsWpf(reported) ? reported : UniqueFor(processId, IsWpf);

    private static bool IsWpf(nint handle)
    {
        const string prefix = "HwndWrapper[";
        var name = new System.Text.StringBuilder(prefix.Length + 1);
        return GetClassName(handle, name, name.Capacity) == prefix.Length &&
            name.ToString() == prefix;
    }

    // A native input service can own visible helper HWNDs in the app process.
    // With a pinned official surface, count all desktop XAML hosts, not helper windows.
    internal static bool SingleWinUiHost(int processId, nint expected, bool existing = false)
    {
        static bool IsHost(nint hwnd)
        {
            const string host = "WinUIDesktopWin32WindowClass";
            var name = new System.Text.StringBuilder(host.Length + 2);
            return GetClassName(hwnd, name, name.Capacity) == host.Length && name.ToString() == host;
        }
        if (expected == 0 || !IsWindowVisible(expected)) return false;
        // A targeted Surface.list cannot reveal a second host, even a hidden one.
        if (existing) return UniqueFor(processId, IsHost, includeHidden: true) == expected;
        return UniqueFor(processId, IsHost(expected) ? IsHost : null) == expected;
    }

    internal static nint UniqueFor(int processId, Func<nint, bool>? matches = null, bool includeHidden = false)
    {
        nint found = 0;
        bool complete = EnumWindows((hwnd, _) =>
        {
            if ((includeHidden || IsWindowVisible(hwnd)) && GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == processId &&
                (matches == null || matches(hwnd)))
            {
                if (found != 0) return false;
                found = hwnd;
            }
            return true;
        }, 0);
        return complete ? found : 0;
    }

    private delegate bool Callback(nint hwnd, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, System.Text.StringBuilder name, int capacity);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Callback callback, nint data);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int id);
}
