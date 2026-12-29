using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Collections;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    // A partial search cannot establish uniqueness. Do not realize templates
    // or call FindName, GetOrCreateElement or an application data provider.
    private (FrameworkElement? Element, string? Error) Find(string name, out FrameworkElement? items,
        bool listsOnly = false, bool rowHostsOnly = false)
    {
        items = null;
        var stack = new Stack<(DependencyObject Node, FrameworkElement? Owner)>();
        stack.Push((root, null));
        FrameworkElement? match = null;
        int remaining = 12_000;
        while (stack.TryPop(out var entry))
        {
            var (node, owner) = entry;
            remaining--;
            // A list query stops before every items host, never at a generated
            // row or a control in its template. Normal sdkName discovery is unchanged.
            if (rowHostsOnly && node is (ItemsControl or ItemsRepeater))
            {
                if (node is (ItemsRepeater or ListView) && node is FrameworkElement { IsLoaded: true } host && host.Name == name)
                {
                    if (match != null) return (null, "AmbiguousElement");
                    match = host;
                }
                continue;
            }
            if (listsOnly && node is (ItemsControl or ItemsRepeater))
            {
                if (node is (ListView or ListBox or ComboBox) &&
                    node is FrameworkElement { IsLoaded: true } list && list.Name == name)
                {
                    if (match != null) return (null, "AmbiguousElement");
                    match = list;
                }
                continue;
            }
            if (node is PasswordBox or TextBox or RichEditBox or NumberBox or AutoSuggestBox or
                (ItemsControl and not ListView)) continue;
            // A realized row can be a scroll target or visual root. Selection
            // stops here; descendants and row models are never selectable.
            if (owner is ItemsRepeater || owner is ListView && node is ListViewItem)
            {
                if (node is FrameworkElement { IsLoaded: true } row && row.Name == name &&
                    (owner is ListView || PlainRoot(row)) && RealizedIndex(owner, row) >= 0)
                {
                    if (match != null) return (null, "AmbiguousElement");
                    match = row;
                    items = owner;
                }
                continue;
            }
            if (node is ListView or ItemsRepeater)
            {
                if (owner != null) continue;
                owner = (FrameworkElement)node;
            }
            if (!listsOnly && !rowHostsOnly && owner == null && node is FrameworkElement { IsLoaded: true } element && element.Name == name)
            {
                if (match != null) return (null, "AmbiguousElement");
                match = element;
            }
            int count = VisualTreeHelper.GetChildrenCount(node);
            if (count > remaining - stack.Count) return (null, "TreeLimit");
            for (int i = 0; i < count; i++) stack.Push((VisualTreeHelper.GetChild(node, i), owner));
        }
        return match == null ? (null, "FieldNotFound") : (match, null);
    }

    private bool Visible(FrameworkElement element, bool allowSelfHidden = false)
    {
        if (!element.IsLoaded || !ReferenceEquals(element.XamlRoot, root.XamlRoot)) return false;
        DependencyObject? node = element;
        for (int i = 0; node != null && i < 128; i++)
        {
            if (node is UIElement ui && (!(ui.Opacity > 0) ||
                (i != 0 || !allowSelfHidden) && ui.Visibility != Visibility.Visible)) return false;
            if (ReferenceEquals(node, root)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private static bool PlainRoot(FrameworkElement row) =>
        row.GetType() == typeof(Border) || row.GetType() == typeof(Grid) || row.GetType() == typeof(StackPanel);

    private static int RealizedIndex(FrameworkElement? owner, FrameworkElement row)
    {
        if (owner is ListView list) return list.IndexFromContainer(row);
        if (owner is not ItemsRepeater panel || !ReferenceEquals(VisualTreeHelper.GetParent(row), panel)) return -1;
        int index = panel.GetElementIndex(row);
        return index >= 0 && ReferenceEquals(panel.TryGetElement(index), row) ? index : -1;
    }

    private sealed class ListLease : IDisposable
    {
        private readonly ItemCollection items;
        private readonly int index;
        private readonly Action invalidate;

        internal ListLease(ItemCollection items, int index, Action invalidate)
        {
            this.items = items;
            this.index = index;
            this.invalidate = invalidate;
            items.VectorChanged += Changed;
        }

        private void Changed(IObservableVector<object> sender, IVectorChangedEventArgs args)
        {
            // A shift and its inverse can leave the same item loaded in the same container.
            if (args.CollectionChange == CollectionChange.Reset || args.Index == index ||
                args.CollectionChange is CollectionChange.ItemInserted or CollectionChange.ItemRemoved && args.Index < index)
                invalidate();
        }

        public void Dispose() => items.VectorChanged -= Changed;
    }

    // A→B→A can happen with no change to the instance, its parent, its
    // DataContext or even its loaded state. Any transition revokes the handle.
    private sealed class RepeaterLease : IDisposable
    {
        private readonly ItemsRepeater panel;
        private readonly FrameworkElement row;
        private readonly Action invalidate;

        internal RepeaterLease(ItemsRepeater panel, FrameworkElement row, Action invalidate)
        {
            this.panel = panel;
            this.row = row;
            this.invalidate = invalidate;
            try
            {
                panel.ElementIndexChanged += Shifted;
                panel.ElementClearing += Clearing;
                panel.ElementPrepared += Prepared;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Shifted(ItemsRepeater sender, ItemsRepeaterElementIndexChangedEventArgs args) =>
            Check(args.Element);

        private void Clearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args) =>
            Check(args.Element);

        private void Prepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args) =>
            Check(args.Element);

        private void Check(UIElement candidate)
        {
            if (ReferenceEquals(candidate, row)) invalidate();
        }

        public void Dispose()
        {
            panel.ElementIndexChanged -= Shifted;
            panel.ElementClearing -= Clearing;
            panel.ElementPrepared -= Prepared;
        }
    }
}
