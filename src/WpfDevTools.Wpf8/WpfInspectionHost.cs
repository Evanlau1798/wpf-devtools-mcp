using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Windows;

namespace WpfDevTools.Inspector;

/// <summary>Development SDK for a self-contained Windows x64 .NET 8.0.34 WPF app.</summary>
public static class WpfInspectionHost
{
    /// <summary>Call once on the loaded window's dispatcher. Await completion on close or cancellation.</summary>
    public static Task ListenAsync(Window window, string serverExecutable, CancellationToken stop = default) =>
        ListenAsync(window, serverExecutable, stop, debugLaunch: false);

    internal static async Task ListenAsync(Window window, string serverExecutable, CancellationToken stop, bool debugLaunch)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.VerifyAccess();
        VerifyRuntime();
        await RunAsync(inspector =>
        {
            var host = inspector.GetType(typeof(WpfInspectionHost).FullName!, throwOnError: true)!;
            var listen = host.GetMethod(nameof(ListenAsync), BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<Window, string, CancellationToken, bool, Task>>();
            return listen(window, serverExecutable, stop, debugLaunch);
        }).ConfigureAwait(false);
    }

    internal static void TryAccept() => _ = Task.Run(async () =>
    {
        try
        {
            VerifyRuntime();
            var sdk = typeof(WpfInspectionHost).Assembly;
            var directory = Path.GetDirectoryName(sdk.Location);
            if (string.IsNullOrEmpty(directory) || Path.GetFileName(directory) != "sdk") return;
            var server = Path.GetFullPath(Path.Join(directory, "..", "server", "WpfDevTools.Mcp.Server.exe"));
            await RunAsync(inspector => inspector.GetType("WpfDevTools.Inspector.ProjectSelection", true)!
                .GetMethod("AcceptAsync", BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate<Func<string, Guid, Task>>()(server, sdk.ManifestModule.ModuleVersionId));
        }
        catch (Exception)
        {
            // A rejected selection must not escape into the application.
        }
    });

    private static void VerifyRuntime()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            Environment.Version != new Version(8, 0, 34) ||
            !Local(typeof(object).Assembly) ||
            !Desktop(typeof(Window).Assembly) || !Desktop(typeof(UIElement).Assembly) ||
            !Desktop(typeof(DependencyProperty).Assembly))
            throw new PlatformNotSupportedException("Use a self-contained Windows x64 .NET 8.0.34 WPF development build.");
    }

    private static async Task RunAsync(Func<Assembly, Task> run)
    {
        var context = new InspectorContext();
        try { await run(context.Payload("WpfDevTools.Inspector")).ConfigureAwait(false); }
        finally { context.Unload(); }
    }

    private static bool Local(Assembly assembly) => !string.IsNullOrEmpty(assembly.Location) &&
        string.Equals(Path.GetDirectoryName(assembly.Location), Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
            StringComparison.OrdinalIgnoreCase);

    private static bool Desktop(Assembly assembly) => Local(assembly) &&
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .StartsWith("8.0.34-servicing.", StringComparison.Ordinal) == true;

    // No probing in the app directory for Inspector dependencies. WPF stays in the default context.
    private sealed class InspectorContext() : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name) => name.Name switch
        {
            "System.Text.Json" or "System.Text.Encodings.Web" or "System.IO.Pipelines" => Payload(name.Name),
            _ => null
        };

        internal Assembly Payload(string name)
        {
            using var file = typeof(WpfInspectionHost).Assembly.GetManifestResourceStream(name + ".dll")
                ?? throw new FileNotFoundException("Missing embedded WPF Inspector component.", name);
            return LoadFromStream(file);
        }
    }
}
