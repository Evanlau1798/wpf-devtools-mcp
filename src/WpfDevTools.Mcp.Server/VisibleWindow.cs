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

    internal static nint UniqueFor(int processId, Func<nint, bool>? matches = null)
    {
        nint found = 0;
        bool complete = EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == processId &&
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
