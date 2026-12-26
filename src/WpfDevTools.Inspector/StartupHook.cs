using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using WpfDevTools.Inspector;

// The .NET startup hook contract requires this name in the global namespace.
// Launch runs before Application.Run. A live development selection has its own authenticated lifetime.
internal static class StartupHook
{
    public static void Initialize()
    {
        const string key = "WPFDEVTOOLS_DEBUG_APP";
        string? expected = Environment.GetEnvironmentVariable(key);
        if (string.IsNullOrEmpty(expected))
        {
#if NET8_0
            WpfInspectionHost.TryAccept();
#else
            ProjectSelection.TryAccept();
#endif
            return;
        }
        Environment.SetEnvironmentVariable(key, null);
        var inspector = typeof(StartupHook).Assembly.Location;
        if (!StringComparer.OrdinalIgnoreCase.Equals(
                Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS"), inspector))
            return;
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);
        if (!StringComparer.OrdinalIgnoreCase.Equals(expected, Environment.ProcessPath) ||
            Assembly.GetEntryAssembly()?.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true)
            return;

#if NET8_0
        var directory = Path.GetFullPath(Path.Join(Path.GetDirectoryName(inspector), "..", "server"));
#else
        var directory = Path.GetDirectoryName(inspector)!;
#endif
        var server = Path.Combine(directory, "WpfDevTools.Mcp.Server.exe");
        if (File.Exists(server))
            EnableMainWindow(server);
    }

    private static void EnableMainWindow(string server)
    {
        bool started = false;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnLoaded), handledEventsToo: true);

        async void OnLoaded(object sender, RoutedEventArgs args)
        {
            if (started || sender is not Window window ||
                !ReferenceEquals(Application.Current?.MainWindow, window))
                return;
            started = true;
            try
            {
#if NET8_0
                await WpfInspectionHost.ListenAsync(window, server, CancellationToken.None, debugLaunch: true);
#else
                await WindowEndpoint.ListenAsync(window, server, CancellationToken.None, debugLaunch: true);
#endif
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or
                UnauthorizedAccessException or OperationCanceledException or NotSupportedException)
            {
                // The launch component must not bring down its development app.
                Debug.WriteLine("WPF DevTools could not serve the main window.");
            }
        }
    }
}
