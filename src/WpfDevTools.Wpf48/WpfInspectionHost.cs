using System.IO;
using System.Windows;

namespace WpfDevTools.Inspector;

/// <summary>Expose one loaded .NET Framework development window until closed or cancelled.</summary>
public static class WpfInspectionHost
{
    /// <summary>Call on the owning dispatcher with the installed local server path.</summary>
    public static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop = default)
    {
        if (window == null) throw new ArgumentNullException(nameof(window));
        const string name = "WpfDevTools.Mcp.Server.exe";
        if (string.IsNullOrWhiteSpace(serverExecutable) || serverExecutable.Length < 3 ||
            serverExecutable[1] != ':' || serverExecutable[2] is not ('\\' or '/') ||
            !name.Equals(Path.GetFileName(serverExecutable), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected an absolute local path to {name}.", nameof(serverExecutable));
        return WindowEndpoint.ListenAsync(window, Path.GetFullPath(serverExecutable), stop);
    }
}
