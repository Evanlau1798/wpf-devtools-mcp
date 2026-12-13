using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed class WinUiFrameSampler(DispatcherQueue queue, FrameworkElement root,
    Func<bool> current, Func<bool> connected) : FrameSampler
{
    protected override bool Sdk => true;
    protected override bool Enqueue(Action action) => queue.TryEnqueue(() => action());
    protected override bool Current() => current() && connected();

    protected override void Subscribe() => CompositionTarget.Rendered += OnRendered;
    protected override void Unsubscribe() => CompositionTarget.Rendered -= OnRendered;
    private void OnRendered(object? sender, RenderedEventArgs args) => Log?.Add(args.FrameDuration.TotalMilliseconds);

    protected override FrameReport CountVisuals(FrameReport report, CancellationToken token)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        int total = 0;
        while (stack.TryPop(out var parent))
        {
            token.ThrowIfCancellationRequested();
            total++;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            if (count > 12_000 - total - stack.Count) return report with { CountError = "TreeLimit" };
            for (int i = 0; i < count; i++)
                stack.Push(VisualTreeHelper.GetChild(parent, i));
        }
        return report with { VisualCount = total };
    }
}
