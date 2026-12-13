using System.IO;
using ModelContextProtocol.Protocol;
using WpfDevTools.Inspector;

namespace WpfDevTools.Mcp.Server;

internal sealed partial class PreviewSession
{
    private bool wpfFrames;

    public Task<CallToolResult> RenderStats(string targetId, CancellationToken cancellationToken) =>
        ExecuteAsync(async token =>
        {
            if (targetId != address) return Stale();
            if (HasWinUi)
            {
                if (winSdk?.RenderStats != true) return Unsupported();
                return await WithWinUiErrors(async limit => Report(await winSdk.Frames(limit), true),
                    token, fromSdk: true);
            }
            if (!wpfFrames) return Unsupported();
            if (pipe == null || selected?.IsCurrent() != true)
            {
                Reset();
                return Stale();
            }
            var response = await Exchange("renderStats", null, token);
            if (response is not { Runtime: null, Observation: null, Summary: null, Binding: null, Number: null })
                throw new InvalidDataException();
            return Report(response.Frames!, false);

            CallToolResult Unsupported() => Failure("Unsupported", "Use a WPF Inspector or WinUI 3 SDK with renderStats.");
            CallToolResult Report(FrameReport measurement, bool sdk)
            {
                if (!measurement.Valid(sdk)) throw new InvalidDataException();
                return Result(new
                {
                    success = true, targetId, framework = sdk ? "winui" : "wpf", source = sdk ? "sdk" : "inspector",
                    scope = "uiThread", eventName = sdk ? "Rendered" : "Rendering", presentation = "unknown",
                    clock = "Stopwatch", measurement.SampleMs, measurement.Callbacks, measurement.Dropped,
                    callbackHz = 1000d * measurement.Callbacks / measurement.SampleMs,
                    measurement.IntervalMs, measurement.FrameDurationMs, measurement.VisualCount, measurement.CountError,
                    visualRoot = sdk ? "windowContent" : "window"
                });
            }
        }, TimeSpan.FromSeconds(10), cancellationToken);
}
