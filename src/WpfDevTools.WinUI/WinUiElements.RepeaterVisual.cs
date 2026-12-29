using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Dispatching;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    private RepeaterVisualSelection? visualRow;

    internal WinUiMessage SelectRepeaterRow(WinUiMessage request, Func<bool> connected)
    {
        Release(endRows: true);
        var reply = request with { SdkName = null, RealizedIndex = null };
        var (element, error) = Find(request.SdkName!, out _, repeatersOnly: true);
        if (element is not ItemsRepeater panel) return reply with { Error = error };
        int index = request.RealizedIndex!.Value;
        if (panel.TryGetElement(index) is not FrameworkElement { Name: "" } row ||
            !PlainRoot(row) || RealizedIndex(panel, row) != index)
            return reply with { Error = "FieldNotFound" };
        if (!connected() || !Visible(row)) return reply with { Error = "StaleElement" };
        var next = new RepeaterVisualSelection(this, panel, row, index, request.SdkName!, request.Session, ++generation);
        visualRow = next;
        if (connected() && next.Current()) return reply with { Generation = next.Generation };
        Release(request.Session);
        return reply with { Error = "StaleElement" };
    }

    private sealed class RepeaterVisualSelection : IDisposable
    {
        private readonly WinUiElements owner;
        private readonly ItemsRepeater panel;
        private readonly int index;
        private readonly string name;
        private readonly WinUiDataContext context;
        private readonly RepeaterLease? lease;
        private readonly DispatcherQueueTimer timer;
        private readonly List<(DependencyObject Node, DependencyProperty Property, long Token)> watches = [];
        private readonly List<FrameworkElement> path = [];
        private readonly long started = Environment.TickCount64;
        private bool revoked;

        internal FrameworkElement Row { get; }
        internal Guid Session { get; }
        internal long Generation { get; }
        internal WinUiContentTree Tree { get; } = new(visualOnly: true);

        internal RepeaterVisualSelection(WinUiElements owner, ItemsRepeater panel, FrameworkElement row,
            int index, string name, Guid session, long generation)
        {
            this.owner = owner;
            this.panel = panel;
            this.index = index;
            this.name = name;
            Row = row;
            Session = session;
            Generation = generation;
            timer = owner.queue.CreateTimer();
            context = new(owner.Root, [row], Invalidate);
            try
            {
                lease = new RepeaterLease(panel, row, Invalidate);
                Watch(row, FrameworkElement.NameProperty);
                Watch(panel, FrameworkElement.NameProperty);
                Watch(panel, ItemsRepeater.ItemsSourceProperty);
                // A local DataContext can shield the leaf from an ancestor's
                // data change. An unload anywhere on the path still revokes it.
                for (DependencyObject? node = row; node != null; node = VisualTreeHelper.GetParent(node))
                {
                    if (node is FrameworkElement element)
                    {
                        path.Add(element);
                        element.Unloaded += Unloaded;
                    }
                    if (ReferenceEquals(node, owner.Root)) break;
                }
                timer.Interval = TimeSpan.FromMilliseconds(Lifetime);
                timer.IsRepeating = false;
                timer.Tick += Expired;
                timer.Start();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool Current()
        {
            // Only the initial selection looks up an element at the supplied
            // index. Later requests validate the bound element and parent.
            if (revoked || !ReferenceEquals(owner.visualRow, this) || Environment.TickCount64 - started >= Lifetime ||
                !owner.IsCurrent() || Row.Name != "" || panel.Name != name || !panel.IsLoaded ||
                !context.Current() || !owner.Visible(Row) ||
                !ReferenceEquals(VisualTreeHelper.GetParent(Row), panel) || panel.GetElementIndex(Row) != index ||
                !ReferenceEquals(owner.Find(name, out _, repeatersOnly: true).Element, panel))
            {
                Invalidate();
                return false;
            }
            return true;
        }

        private void Watch(DependencyObject node, DependencyProperty property) =>
            watches.Add((node, property, node.RegisterPropertyChangedCallback(property, Changed)));

        private void Changed(DependencyObject sender, DependencyProperty property) => Invalidate();
        private void Unloaded(object sender, RoutedEventArgs e) => Invalidate();
        private void Expired(DispatcherQueueTimer sender, object args) => Invalidate();

        private void Invalidate()
        {
            revoked = true;
            if (ReferenceEquals(owner.visualRow, this)) owner.Release(Session);
        }

        public void Dispose()
        {
            revoked = true;
            timer.Stop();
            timer.Tick -= Expired;
            lease?.Dispose();
            foreach (var (node, property, token) in watches) node.UnregisterPropertyChangedCallback(property, token);
            foreach (var element in path) element.Unloaded -= Unloaded;
            context.Dispose();
        }
    }
}
