using System.Diagnostics;
using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;
using WpfDevTools.Mcp.Server.WinUI;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private readonly Func<IReadOnlyList<WindowEndpoint>> discoverWindows;

    internal PreviewSession() : this(WindowEndpoint.Discover) { }

    internal PreviewSession(Func<IReadOnlyList<WindowEndpoint>> discoverWindows)
        => this.discoverWindows = discoverWindows;

    public Task<CallToolResult> Processes(CancellationToken cancellationToken, string framework = "wpf",
        int? processId = null, long? windowHandle = null)
    {
        // Discovery never touches the active connection. Its cancellation and failures
        // must not run the reset path used for an interrupted in-flight exchange.
        cancellationToken.ThrowIfCancellationRequested();
        if (processId is <= 0 || windowHandle is <= 0)
            return Task.FromResult(Failure("InvalidTarget", "Use positive process and window identifiers."));
        if (framework is not ("wpf" or "winui"))
            return Task.FromResult(Failure("InvalidFramework", "Use wpf or winui."));

        // Enumerate only advertised development endpoints. This is independent of
        // connect's short-lived choices and never opens an Inspector connection.
        var scope = new TargetScope(processId, windowHandle);
        try
        {
            if (framework == "winui")
            {
                var targets = WinUiTarget.Discover(scope.Matches);
                cancellationToken.ThrowIfCancellationRequested();
                var available = targets.Select(w => new
                {
                    processId = w.Endpoint.Owner.Id, windowHandle = w.Endpoint.Handle,
                    executableName = Path.GetFileName(w.Endpoint.Owner.Executable), w.Sources
                });
                return Task.FromResult(Result(new { success = true, framework, windows = available, truncated = false }));
            }
            var endpoints = discoverWindows();
            cancellationToken.ThrowIfCancellationRequested();
            var matches = endpoints.Where(scope.Matches).OrderBy(e => e.Owner.Id)
                .ThenBy(e => e.Handle).Take(65).ToArray();
            var windows = matches.Take(64).Select(e => new
            {
                processId = e.Owner.Id,
                windowHandle = e.Handle,
                executableName = Path.GetFileName(e.Owner.Executable)
            });
            var result = Result(new { success = true, framework, windows, truncated = matches.Length > 64 });
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(result);
        }
        catch (WinUiFault fault) { return Task.FromResult(WinUiError(fault.Message)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Task.FromResult(Failure("DiscoveryFailed", "Check that the development endpoints are available. The current session is unchanged."));
        }
    }

    public Task<CallToolResult> Ping(string targetId, CancellationToken cancellationToken) =>
        ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            var started = Stopwatch.GetTimestamp();
            if (HasWinUi)
            {
                double? sdkElapsed = null;
                if (winSdk != null)
                {
                    using var bound = CancellationTokenSource.CreateLinkedTokenSource(token);
                    bound.CancelAfter(TimeSpan.FromSeconds(3));
                    await winSdk.Ping(bound.Token);
                    sdkElapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    if (winApp == null)
                        return Result(new
                        {
                            success = true, targetId, probe = "winui-dispatcher",
                            processId = winSdk.Window.Owner.Id, windowHandle = winSdk.Window.Handle,
                            elapsedMs = sdkElapsed
                        });
                }
                return await HandleWinUiFaults(async () =>
                {
                    var officialStart = Stopwatch.GetTimestamp();
                    var surface = await winApp!.ProbeSurface(token);
                    var officialEnd = Stopwatch.GetTimestamp();
                    // The SDK can disappear while WinApp runs. Finish both checks before reporting a time.
                    await CheckCompanion(fromSdk: false, token);
                    var finished = Stopwatch.GetTimestamp();
                    return Result(new
                    {
                        success = true, targetId, probe = "winui-surface",
                        processId = surface.ProcessId, windowHandle = surface.Window,
                        elapsedMs = Stopwatch.GetElapsedTime(started, finished).TotalMilliseconds,
                        surfaceElapsedMs = Stopwatch.GetElapsedTime(officialStart, officialEnd).TotalMilliseconds,
                        surface.ProcessStartMs, surface.CliElapsedMs,
                        dispatcherElapsedMs = sdkElapsed,
                        dispatcherRecheckMs = sdkElapsed == null ? (double?)null :
                            Stopwatch.GetElapsedTime(officialEnd, finished).TotalMilliseconds
                    });
                }, fromSdk: false);
            }

            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            var reply = await Exchange("ping", null, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            if (reply is not { Runtime: { } runtime, Summary: null, Observation: null, Binding: null, Number: null })
                throw new InvalidDataException();
            return Result(new
            {
                success = true, targetId, probe = "wpf-dispatcher",
                processId = selected.Owner.Id, windowHandle = selected.Handle,
                runtime = runtime.Framework, architecture = runtime.Architecture,
                elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds
            });
        }, TimeSpan.FromSeconds(8), cancellationToken);
}
