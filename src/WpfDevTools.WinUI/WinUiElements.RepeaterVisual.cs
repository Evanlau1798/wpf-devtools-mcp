using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Dispatching;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    private VisualRowSelection? visualRow;

    internal WinUiMessage SelectRealizedRow(WinUiMessage request, Func<bool> connected)
    {
        Release(endRows: true);
        var reply = request with { SdkName = null, RealizedIndex = null };
        var (panel, error) = Find(request.SdkName!, out _, rowHostsOnly: true);
        if (panel == null) return reply with { Error = error };
        int index = request.RealizedIndex!.Value;
        FrameworkElement? row = panel switch
        {
            ItemsRepeater repeater => repeater.TryGetElement(index) as FrameworkElement,
            ListView list when request.Method == "selectRealizedRow" && SupportedList(list) =>
                list.ContainerFromIndex(index) as FrameworkElement,
            _ => null
        };
        if (row is not { Name: "" } || !OwnedRow(panel, row, index))
            return reply with { Error = "FieldNotFound" };
        if (!connected() || !Visible(row)) return reply with { Error = "StaleElement" };
        var next = new VisualRowSelection(this, panel, row, index, request.SdkName!, request.Session, ++generation);
        visualRow = next;
        if (connected() && next.Current()) return reply with { Generation = next.Generation };
        Release(request.Session);
        return reply with { Error = "StaleElement" };
    }

    // Direct Items and exact framework ObservableCollection<T> deliver the
    // collection notifications needed to reject an index round trip. Never
    // inspect or enumerate user collection implementations to infer that contract.
    private static bool SupportedList(ListView list)
    {
        if (list.GetType() != typeof(ListView) || list.ItemsPanelRoot is not ItemsStackPanel) return false;
        var type = list.ItemsSource?.GetType();
        return type == null || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ObservableCollection<>);
    }

    private static bool OwnedRow(FrameworkElement panel, FrameworkElement row, int index) =>
        panel switch
        {
            ItemsRepeater repeater => PlainRoot(row) && ReferenceEquals(VisualTreeHelper.GetParent(row), repeater) &&
                repeater.GetElementIndex(row) == index,
            ListView list => row.GetType() == typeof(ListViewItem) &&
                list.ItemsPanelRoot is ItemsStackPanel host && ReferenceEquals(VisualTreeHelper.GetParent(row), host) &&
                list.IndexFromContainer(row) == index,
            _ => false
        };

    private sealed class VisualRowSelection : IDisposable
    {
        private readonly WinUiElements owner;
        private readonly FrameworkElement panel;
        private readonly int index;
        private readonly string name;
        private readonly WinUiDataContext context;
        private readonly IDisposable? lease;
        private readonly DispatcherQueueTimer timer;
        private readonly List<(DependencyObject Node, DependencyProperty Property, long Token)> watches = [];
        private readonly List<FrameworkElement> path = [];
        private readonly long started = Environment.TickCount64;
        private bool revoked;

        internal FrameworkElement Row { get; }
        internal Guid Session { get; }
        internal long Generation { get; }
        internal WinUiContentTree Tree { get; } = new(visualOnly: true);

        internal VisualRowSelection(WinUiElements owner, FrameworkElement panel, FrameworkElement row,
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
                Watch(row, FrameworkElement.NameProperty);
                Watch(panel, FrameworkElement.NameProperty);
                if (panel is ItemsRepeater repeater)
                {
                    lease = new RepeaterLease(repeater, row, Invalidate);
                    Watch(panel, ItemsRepeater.ItemsSourceProperty);
                }
                else if (panel is ListView list)
                {
                    lease = new ListLease(list.Items, index, Invalidate);
                    list.ContainerContentChanging += ContainerChanged;
                    Watch(panel, ItemsControl.ItemsSourceProperty);
                    Watch(row, ContentControl.ContentProperty);
                }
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
                !OwnedRow(panel, Row, index) ||
                !ReferenceEquals(owner.Find(name, out _, rowHostsOnly: true).Element, panel))
            {
                Invalidate();
                return false;
            }
            return true;
        }

        private void Watch(DependencyObject node, DependencyProperty property) =>
            watches.Add((node, property, node.RegisterPropertyChangedCallback(property, Changed)));

        private void ContainerChanged(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (ReferenceEquals(args.ItemContainer, Row)) Invalidate();
        }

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
            if (panel is ListView list) list.ContainerContentChanging -= ContainerChanged;
            foreach (var (node, property, token) in watches) node.UnregisterPropertyChangedCallback(property, token);
            foreach (var element in path) element.Unloaded -= Unloaded;
            context.Dispose();
        }
    }
}
