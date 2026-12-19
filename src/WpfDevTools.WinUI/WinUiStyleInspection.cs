using Microsoft.UI.Xaml;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    internal WinUiMessage Styles(WinUiMessage request, Func<bool> connected)
    {
        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session || active.Generation != request.Generation ||
            !connected() || !active.Current()) return stale;
        var unavailable = request with { Error = "StylesUnavailable" };
        var element = active.Field;
        try
        {
            var local = element.ReadLocalValue(FrameworkElement.StyleProperty);
            var head = element.Style;
            string state = ReferenceEquals(local, DependencyProperty.UnsetValue) ? "Unset" :
                local == null ? "Null" : "Style";
            // FrameworkElement.Style does not expose implicit, template or theme styles.
            // Neither an empty list nor a matching setter value proves their absence.
            if (state == "Style" ? head == null || !ReferenceEquals(local, head) : head != null) return unavailable;
            var layers = new List<WinUiStyleLayer>();
            var seen = new HashSet<Style>(ReferenceEqualityComparer.Instance);
            for (var style = head; style != null; style = style.BasedOn)
            {
                if (layers.Count == WinUiStyles.MaxDepth || !seen.Add(style) || !connected()) return unavailable;
                var type = style.TargetType;
                if (type == null || type.Assembly != typeof(FrameworkElement).Assembly ||
                    !type.IsInstanceOfType(element)) return unavailable;
                var instance = ProjectionLabel(request.Session, style);
                layers.Add(new(instance, type.Name, style.IsSealed, style.Setters.Count));
            }

            var chain = new WinUiStyles(state, layers.ToArray());
            if (!connected() || !active.Current()) return stale;
            if (!chain.Valid() || !ReferenceEquals(local, element.ReadLocalValue(FrameworkElement.StyleProperty)) ||
                !ReferenceEquals(head, element.Style)) return unavailable;
            return request with { StyleChain = chain };
        }
        catch (Exception e) when (e is not (AccessViolationException or OutOfMemoryException))
        {
            return unavailable;
        }
    }
}
