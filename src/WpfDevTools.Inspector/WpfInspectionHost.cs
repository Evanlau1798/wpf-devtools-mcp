using System.IO;
using System.Windows;

namespace WpfDevTools.Inspector;

/// <summary>Expose one loaded development window until closed or cancelled.
/// Call on the window dispatcher. The MCP host controls tool approval.</summary>
public static class WpfInspectionHost
{
    /// <summary>Report a non-sensitive event your app already observes during this window's initialization.
    /// Forward synchronously on its dispatcher, before Initialized. Does not enable or subscribe to diagnostics.
    /// Records at most 128 built-in Button Width/Height reports; duplicate or incomplete evidence is not used.</summary>
    public static void RecordStaticResource(Window window, System.Windows.Diagnostics.StaticResourceResolvedEventArgs resolution)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(resolution);
        StaticResourceReports.Record(window, resolution.TargetObject, resolution.TargetProperty,
            resolution.ResourceKey, resolution.ResourceDictionary);
    }

    private const string ServerName = "WpfDevTools.Mcp.Server.exe";

    public static Task ListenAsync(Window window, CancellationToken stop = default) =>
        ListenAsync(window, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WpfDevTools.Preview", ServerName), stop);

    /// <summary>Use a specific local build of the server instead of the preview installation.</summary>
    public static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop = default) =>
        ListenAsync(window, serverExecutable, stop, debugLaunch: false);

    internal static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop, bool debugLaunch)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverExecutable);
        if (!Path.IsPathFullyQualified(serverExecutable) ||
            !ServerName.Equals(Path.GetFileName(serverExecutable), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Expected an absolute path to {ServerName}.", nameof(serverExecutable));
#if NET8_0
        if (!StoredValue.Available) throw new PlatformNotSupportedException("Unsupported WindowsBase property storage.");
#endif
        return WindowEndpoint.ListenAsync(window, Path.GetFullPath(serverExecutable), stop, debugLaunch);
    }
}
