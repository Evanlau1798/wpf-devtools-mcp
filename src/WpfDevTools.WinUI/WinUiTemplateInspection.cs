using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal WinUiMessage TemplateParts(WinUiMessage request, Func<bool> connected)
    {
        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        var unavailable = request with { Error = "TemplateUnavailable" };
        if (active.Field is not Control owner) return unavailable;
        try
        {
            // A visible parent alone could be a content presenter or application
            // content. Only follow a contiguous branch of live owner witnesses.
            var template = owner.Template;
            if (template == null || VisualTreeHelper.GetChildrenCount(owner) != 1) return unavailable;
            var top = VisualTreeHelper.GetChild(owner, 0);
            var pending = new Stack<(DependencyObject Part, int? Index, DependencyObject Parent)>();
            pending.Push((top, null, owner));
            var nodes = new List<WinUiPart>();
            int skipped = 0;
            while (pending.TryPop(out var item))
            {
                if (!connected()) return stale;
                if (!ReferenceEquals(VisualTreeHelper.GetParent(item.Part), item.Parent)) return unavailable;
                if (item.Part is not FrameworkElement { IsLoaded: true } part ||
                    part is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ItemsControl or ItemsRepeater ||
                    !ReferenceEquals(part.XamlRoot, owner.XamlRoot))
                {
                    skipped++;
                    continue;
                }
                string? property = Witness(part, owner);
                bool frameworkRoot = property == null && item.Index == null;
                if (frameworkRoot) property = FrameworkPart(part, owner);
                if (property == null)
                {
                    skipped++;
                    continue;
                }
                int index = nodes.Count;
                string? name = WinUiMessage.ValidName(part.Name) ? part.Name : null;
                nodes.Add(new(ProjectionLabel(request.Session, part), item.Index, part.GetType().Name, name, property));
                int count = VisualTreeHelper.GetChildrenCount(part);
                if (count < 0 || count > WinUiTemplate.Limit - nodes.Count - skipped - pending.Count) return unavailable;
                if (frameworkRoot)
                {
                    skipped += count;
                    continue;
                }
                for (int i = count - 1; i >= 0; i--)
                    pending.Push((VisualTreeHelper.GetChild(part, i), index, part));
            }

            if (!connected() || !active.Current()) return stale;
            var parts = new WinUiTemplate(owner.GetType().Name, nodes.ToArray(), skipped);
            if (!parts.Valid() || !ReferenceEquals(owner.Template, template) ||
                parts.HasFrameworkRoot && FrameworkPart((FrameworkElement)top, owner) != nodes[0].EvidenceProperty ||
                VisualTreeHelper.GetChildrenCount(owner) != 1 || !ReferenceEquals(VisualTreeHelper.GetChild(owner, 0), top))
                return unavailable;
            return request with { TemplateParts = parts };
        }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException)) { return unavailable; }
    }

    // The DP store can be overwritten independently of the framework's loaded part.
    // Read the built-in typed accessor and require the same realized visual root.
    private static string? FrameworkPart(FrameworkElement node, Control owner) => owner switch
    {
        ItemsView items when node.Name == "PART_ScrollView" && ReferenceEquals(items.ScrollView, node) =>
            "ItemsView.ScrollView",
        ScrollView view when node.Name == "PART_ScrollPresenter" && ReferenceEquals(view.ScrollPresenter, node) =>
            "ScrollView.ScrollPresenter",
        _ => null
    };

    private static string? Witness(FrameworkElement node, Control owner)
    {
        // Do not create a binding, look up names, realize a child or request a refresh.
        bool Identifies(DependencyProperty property) =>
            node.GetBindingExpression(property) is { } expression &&
            expression.ParentBinding?.RelativeSource?.Mode == RelativeSourceMode.TemplatedParent &&
            ReferenceEquals(expression.DataItem, owner);

        if (Identifies(FrameworkElement.WidthProperty)) return "FrameworkElement.Width";
        if (Identifies(FrameworkElement.HeightProperty)) return "FrameworkElement.Height";
        if (Identifies(UIElement.OpacityProperty)) return "UIElement.Opacity";
        if (Identifies(UIElement.VisibilityProperty)) return "UIElement.Visibility";
        return null;
    }
}
