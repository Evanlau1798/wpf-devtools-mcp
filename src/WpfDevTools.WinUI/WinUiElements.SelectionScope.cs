using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    private sealed partial class Selection
    {
        internal bool VisibilityOnly { get; private set; }

        private void Watch(DependencyObject node, DependencyProperty property) =>
            watches.Add((node, property, node.RegisterPropertyChangedCallback(property, Changed)));

        // A local context on the selected element can mask a change on an ancestor.
        private void ObserveVisibilityContext(bool subscribe)
        {
            foreach (var watch in watches)
            {
                if (watch.Property != UIElement.VisibilityProperty || watch.Node is not FrameworkElement ancestor ||
                    ReferenceEquals(ancestor, element)) continue;
                if (subscribe) ancestor.DataContextChanged += VisibilityContextChanged;
                else ancestor.DataContextChanged -= VisibilityContextChanged;
            }
        }

        private void VisibilityContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) => Invalidate();

        private void Changed(DependencyObject node, DependencyProperty property)
        {
            if (!ReferenceEquals(this, owner.selected)) return;
            if (property != FrameworkElement.NameProperty && property != ContentControl.ContentProperty)
            {
                if (Observer.IsVisibility &&
                    (VisibilityOnly || ReferenceEquals(node, element) && property == UIElement.VisibilityProperty) &&
                    CurrentVisibility())
                {
                    if (!VisibilityOnly && element.Visibility != Visibility.Visible)
                    {
                        // The ordinary selection would die here. Only the running watch may keep this instance.
                        VisibilityOnly = true;
                        update = null;
                        Outline.Clear();
                        Route.Dispose();
                        Retention.Dispose();
                    }
                    return;
                }
                if (!VisibilityOnly && owner.Visible(element)) return;
            }
            owner.Release(endRows: true);
        }

        // The ID identifies the selected instance. Retention never resolves another name.
        internal bool ListOnly => element is ListView or ListBox or ComboBox;
        internal bool CurrentList() => ListOnly && HasLivePath() &&
            ReferenceEquals(owner.Find(name, out _, listsOnly: true).Element, element);
        internal bool CurrentVisual() => items == null ? CurrentInstance() : CurrentForScroll();
        internal bool CurrentInstance() => !ListOnly && items == null && HasLivePath();

        private bool HasLivePath(bool forVisibility = false) => (!VisibilityOnly || forVisibility) &&
            ReferenceEquals(this, owner.selected) && Environment.TickCount64 - started < Lifetime &&
            owner.IsCurrent() && element.Name == name && context.Current() && owner.Visible(element, forVisibility);

        private bool CurrentVisibility() => !ListOnly && items == null && HasLivePath(forVisibility: true);

        internal bool CurrentVisibilityRequest() => CurrentVisibility() &&
            ReferenceEquals(owner.Find(name, out var source).Element, element) && source == null;

        internal bool Current() => items == null && CurrentForScroll();

        internal bool CurrentForScroll() => !ListOnly && HasLivePath() &&
            (items == null || rowIndex >= 0 && RealizedIndex(items, element) == rowIndex) &&
            ReferenceEquals(owner.Find(name, out var source).Element, element) && ReferenceEquals(source, items);
    }
}
