using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WpfDevTools.Inspector;

namespace WpfDevTools.WinUI;

internal sealed partial class WinUiElements
{
    // Called by the window dispatcher. An SDK selection never resolves by name
    // to a different instance, even when a replacement looks identical.
    internal WinUiMessage Xaml(WinUiMessage request, Func<bool> connected, CancellationToken token)
    {
        var stale = request with { Error = "StaleElement" };
        if (selected is not { } active || active.Session != request.Session ||
            active.Generation != request.Generation || !connected() || !active.Current()) return stale;
        try
        {
            var result = WinUiXaml.Capture(active.Field, request, token);
            return connected() && active.Current() ? result : stale;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is not (OutOfMemoryException or AccessViolationException))
        {
            return request with { Error = "XamlUnavailable" };
        }
    }
}

internal static class WinUiXaml
{
    private static readonly HashSet<Type> Shapes =
    [
        typeof(Grid), typeof(StackPanel), typeof(Border), typeof(ContentControl), typeof(Button),
        typeof(ToggleButton), typeof(CheckBox), typeof(RadioButton), typeof(TextBlock), typeof(Image)
    ];

    internal static WinUiMessage Capture(FrameworkElement root, WinUiMessage request, CancellationToken token)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<SnippetNode>();
        int remaining = 128;
        if (!Visit(root, null, 0)) return request with { Error = "XamlLimit" };
        return nodes.Count == 0 ? request with { Error = "XamlUnavailable" } : request with { Snippet = [.. nodes] };

        bool Visit(FrameworkElement element, int? parent, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (--remaining < 0 || depth > 48) return false;
            var outer = parent is int p ? nodes[p] : null;
            if (element is PasswordBox or TextBox or RichEditBox or NumberBox or AutoSuggestBox)
            {
                outer?.Mark("Protected");
                return true;
            }

            var actual = element.GetType();
            var shape = actual;
            while (shape != null && !Shapes.Contains(shape)) shape = shape.BaseType;
            if (shape == null)
            {
                outer?.Mark("UnsupportedType");
                return true;
            }

            int index = nodes.Count;
            var row = new SnippetNode(parent, WinUiMessage.ValidName(actual.Name) ? actual.Name : shape.Name,
                shape.Name, new(StringComparer.Ordinal), [], [], []);
            nodes.Add(row);
            if (shape != actual) row.Mark("CustomType");
            if (element is Control) row.Mark("Template");
            if (element is Grid) row.Mark("GridDefinitions");
            if (element.Name is { Length: > 0 } name)
            {
                if (WinUiMessage.ValidName(name) && names.Add(name)) row.Attributes.Add("Name", name);
                else row.Mark("Name");
            }

            Record(FrameworkElement.WidthProperty, "Width");
            Record(FrameworkElement.HeightProperty, "Height");
            if (element is StackPanel) Record(StackPanel.OrientationProperty, "Orientation");
            if (element is TextBlock)
            {
                row.Mark(element.GetBindingExpression(TextBlock.TextProperty) == null ? "Text" : "Dynamic:Text");
                return true;
            }
            if (element is Image) return true;
            if (element is ContentControl && element.GetBindingExpression(ContentControl.ContentProperty) != null)
            {
                row.Mark("Dynamic:Content");
                return true;
            }

            var children = new List<DependencyObject>();
            var omitted = WinUiContentTree.Content(element, children, remaining, token);
            if (omitted == "Limit") return false;
            if (omitted != null) row.Mark(omitted);
            foreach (var child in children)
                if (child is FrameworkElement item && !Visit(item, index, depth + 1)) return false;
            return true;

            // A local value can also come from x:Bind. It is an observation,
            // not evidence of an authored literal or of the original source.
            void Record(DependencyProperty property, string key)
            {
                if (element.GetBindingExpression(property) != null)
                {
                    row.Mark("Dynamic:" + key);
                    return;
                }
                var value = element.ReadLocalValue(property);
                if (ReferenceEquals(value, DependencyProperty.UnsetValue)) return;
                if (value is double size && double.IsFinite(size) && size >= 0 && key != "Orientation")
                    row.Attributes.Add(key, size.ToString("R", CultureInfo.InvariantCulture));
                else if (key == "Orientation" && value is Orientation.Horizontal or Orientation.Vertical)
                    row.Attributes.Add(key, value is Orientation.Horizontal ? "Horizontal" : "Vertical");
                else row.Mark(key);
            }
        }
    }

    private static void Mark(this SnippetNode node, string reason)
    {
        if (!node.Omissions.Contains(reason)) node.Omissions.Add(reason);
    }
}
