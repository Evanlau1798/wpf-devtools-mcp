using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace WpfDevTools.WinUI;

// A parent can mark DataContextChanged handled even though its descendants
// inherit the new value. A DP callback on a leaf also misses that transition.
// Keep the path only for the lifetime of the validation batch or selection.
internal sealed class WinUiDataContext : IDisposable
{
    private readonly Action invalidate;
    private readonly Path[] paths;
    private readonly HashSet<FrameworkElement> sources = new(ReferenceEqualityComparer.Instance);
    private bool disposed;

    private sealed class Path
    {
        private readonly FrameworkElement element;
        private readonly DependencyObject[] chain;
        private readonly WeakReference<object>? data;
        private readonly int local;

        internal Path(FrameworkElement element, DependencyObject root, HashSet<FrameworkElement> sources)
        {
            this.element = element;
            var nodes = new List<DependencyObject>();
            for (DependencyObject? node = element; ; node = VisualTreeHelper.GetParent(node))
            {
                if (node == null || nodes.Count >= 128)
                    throw new InvalidOperationException("The registered visual path has changed.");
                nodes.Add(node);
                if (ReferenceEquals(node, root)) break;
            }
            chain = nodes.ToArray();
            data = element.DataContext is { } value ? new(value) : null;
            local = LocalSource();
            // A local context shields its branch from changes on more distant ancestors.
            for (int i = 0; i < chain.Length && i <= local; i++)
                if (chain[i] is FrameworkElement source) sources.Add(source);
        }

        private int LocalSource()
        {
            for (int i = 0; i < chain.Length; i++)
                if (chain[i] is FrameworkElement item &&
                    !ReferenceEquals(item.ReadLocalValue(FrameworkElement.DataContextProperty), DependencyProperty.UnsetValue))
                    return i;
            return chain.Length;
        }

        internal bool Matches()
        {
            if (!element.IsLoaded) return false;
            for (int i = 1; i < chain.Length; i++)
                if (!ReferenceEquals(VisualTreeHelper.GetParent(chain[i - 1]), chain[i])) return false;
            if (local != LocalSource()) return false;
            var current = element.DataContext;
            return data == null ? current == null :
                data.TryGetTarget(out var previous) && ReferenceEquals(previous, current);
        }
    }

    internal WinUiDataContext(DependencyObject root, FrameworkElement[] elements, Action invalidate)
    {
        this.invalidate = invalidate;
        paths = elements.Select(element => new Path(element, root, sources)).ToArray();
        try
        {
            foreach (var source in sources)
            {
                source.DataContextChanged += Changed;
                source.Unloaded += Unloaded;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Current() => !disposed && paths.All(path => path.Matches());

    private void Changed(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        // A reentrant app handler may already have restored A before we receive B.
        // Duplicate notifications with the same data and origin are harmless.
        if (!disposed && (!ReferenceEquals(sender.DataContext, args.NewValue) || !Current()))
            invalidate();
    }

    private void Unloaded(object sender, RoutedEventArgs args)
    {
        if (!disposed) invalidate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var source in sources)
        {
            source.DataContextChanged -= Changed;
            source.Unloaded -= Unloaded;
        }
        sources.Clear();
    }
}
