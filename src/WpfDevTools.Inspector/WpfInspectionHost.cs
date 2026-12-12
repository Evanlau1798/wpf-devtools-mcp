using System.IO;
using System.Windows;

namespace WpfDevTools.Inspector;

/// <summary>Expose one loaded development window until closed or cancelled.
/// Call on the window dispatcher. The MCP host controls tool approval.</summary>
public static class WpfInspectionHost
{
    private const string ServerName = "WpfDevTools.Mcp.Server.exe";

    public static Task ListenAsync(Window window, CancellationToken stop = default) =>
        ListenAsync(window, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WpfDevTools.Preview", ServerName), stop);

    /// <summary>Use a specific local build of the server instead of the preview installation.</summary>
    public static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverExecutable);
        if (!Path.IsPathFullyQualified(serverExecutable) ||
            !ServerName.Equals(Path.GetFileName(serverExecutable), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected an absolute path to {ServerName}.", nameof(serverExecutable));
        return WindowEndpoint.ListenAsync(window, Path.GetFullPath(serverExecutable), stop);
    }
}
