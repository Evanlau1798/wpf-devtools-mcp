using System.Runtime.InteropServices;

namespace WpfDevTools.Mcp.Server;

internal static class VisibleWindow
{
    internal static nint UniqueFor(int processId)
    {
        nint found = 0;
        bool complete = EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == processId)
            {
                if (found != 0) return false;
                found = hwnd;
            }
            return true;
        }, 0);
        return complete ? found : 0;
    }

    private delegate bool Callback(nint hwnd, nint data);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Callback callback, nint data);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int id);
}
