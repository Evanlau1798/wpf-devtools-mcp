using System.Runtime.InteropServices;
using System.Text;

namespace WpfDevTools.Inspector;

internal sealed record NativeCaption(string Status, string? Title = null)
{
    private const int Limit = 256;

    internal bool Valid() => Status switch
    {
        "Read" => Title is { Length: > 0 and <= Limit } && !Title.Contains('\0'),
        "TooLong" or "EmptyOrUnavailable" => Title == null,
        _ => false
    };

    // Run on the original window's UI thread. Do not dispatch WM_GETTEXT or read a bound property.
    internal static NativeCaption? Read(nint handle, Func<bool> current, CancellationToken token)
    {
        bool IsCurrent()
        {
            token.ThrowIfCancellationRequested();
            return current() && handle != 0 &&
                GetWindowThreadProcessId(handle, out int pid) == GetCurrentThreadId() && pid == Environment.ProcessId;
        }

        if (!IsCurrent()) return null;
        var buffer = new char[Limit + 2];
        int length;
        try { length = InternalGetWindowText(handle, buffer, buffer.Length); }
        catch (EntryPointNotFoundException) { length = 0; }
        if (!IsCurrent()) return null;
        if (length > Limit) return new("TooLong");
        if (length <= 0) return new("EmptyOrUnavailable");
        var title = new string(buffer, 0, length);
        if (title.Contains('\0') || string.Concat(title.EnumerateRunes()) != title)
            return new("EmptyOrUnavailable");
        return new("Read", title);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int InternalGetWindowText(nint hwnd, [Out] char[] buffer, int max);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
