using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfDevTools.Inspector;

internal sealed class WindowFrameSampler(Window window, WindowInspection inspection, Func<bool> current) : FrameSampler
{
    protected override bool Sdk => false;

    protected override bool Enqueue(Action action)
    {
        if (window.Dispatcher.HasShutdownStarted) return false;
        return window.Dispatcher.InvokeAsync(action, DispatcherPriority.Normal).Status !=
            DispatcherOperationStatus.Aborted;
    }

    protected override bool Current() => window.IsLoaded && window.IsVisible &&
        PresentationSource.FromVisual(window)?.RootVisual == window && current();

    protected override void Subscribe() => CompositionTarget.Rendering += OnRendering;
    protected override void Unsubscribe() => CompositionTarget.Rendering -= OnRendering;

    private void OnRendering(object? sender, EventArgs args) => Log?.Add();

    protected override FrameReport CountVisuals(FrameReport report, CancellationToken token)
    {
        var tally = inspection.CountVisuals(null, token);
        return report with { VisualCount = tally.Total, CountError = tally.Error };
    }
}
